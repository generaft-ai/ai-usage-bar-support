"""Offline contract tests for the synchronous Sakana companion. No SDK required."""
from contextlib import redirect_stderr, redirect_stdout
import hashlib
import importlib.util
from io import StringIO
from pathlib import Path, PureWindowsPath
import subprocess
from types import SimpleNamespace
import unittest
from unittest.mock import Mock, patch
import uuid


_source = Path(__file__).resolve().parents[1] / "sakana_sessions.py"
_spec = importlib.util.spec_from_file_location("sakana_sessions", _source)
sessions = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(sessions)

BASE = "https://api.sakana.ai/v1"
KEY = "synthetic-secret-never-forward"
QUESTION = "PRIVATE-PROMPT\n架空の質問"
ANSWER = "PRIVATE-ANSWER\n架空の回答"
OWNER = hashlib.sha256(("Sakana\n" + KEY).encode("utf-8")).hexdigest().upper()
CHAT_ID = uuid.UUID("12345678-1234-4abc-8123-123456789abc")
INSTALL = PureWindowsPath(r"C:\Offline Test\Sessions")
STAMP = 1800000000


def choice(reason="stop", content=ANSWER):
    return SimpleNamespace(finish_reason=reason, message=SimpleNamespace(content=content))


def response(status="completed", text=ANSWER):
    return SimpleNamespace(status=status, output_text=text)


class CompanionTest(unittest.TestCase):
    def setUp(self):
        self.chat = Mock(return_value=SimpleNamespace(choices=[choice()]))
        self.respond = Mock(return_value=response())
        self.client = SimpleNamespace(
            base_url=BASE + "/", api_key=KEY,
            chat=SimpleNamespace(completions=SimpleNamespace(create=self.chat)),
            responses=SimpleNamespace(create=self.respond),
        )
        self.run = Mock(return_value=SimpleNamespace(returncode=0))
        self.clock = Mock(return_value=STAMP + 0.99)
        self.allowed = {name: "fixture-" + name for name in (
            "SystemRoot", "WINDIR", "USERPROFILE", "LOCALAPPDATA", "APPDATA", "TEMP", "TMP"
        )}
        env = dict(self.allowed, SAKANA_API_KEY=KEY, OPENAI_API_KEY=KEY,
                   OTHER_SECRET=QUESTION, PATH="unused", PYTHONPATH="unused")
        self.exists, self.link = True, False
        fixture = self

        class FixturePath(PureWindowsPath):
            def resolve(self):
                return self

            def is_file(self):
                return fixture.exists

            def is_symlink(self):
                return fixture.link

        # Replace dependencies on this module only. Never read the installed
        # application's files or environment, or start a real child process.
        fake_process = SimpleNamespace(
            run=self.run, DEVNULL=subprocess.DEVNULL, CREATE_NO_WINDOW=0x08000000,
            SubprocessError=subprocess.SubprocessError,
        )
        mocks = patch.multiple(
            sessions, Path=FixturePath, __file__=str(INSTALL / "sakana_sessions.py"),
            os=SimpleNamespace(environ=env), time=SimpleNamespace(time=self.clock),
            subprocess=fake_process,
        )
        mocks.start()
        self.addCleanup(mocks.stop)

    def conversation(self, **kwargs):
        return sessions.Conversation(self.client, **kwargs)

    def check_receipt(self, call, conversation_id, stamp=STAMP, verification=False):
        args, kwargs = call
        self.assertEqual(args, ([str(INSTALL / "AIUsageBarSessions.exe"), "--sakana-receipt-v1"],))
        expected = f"AUB1 {OWNER} {conversation_id.hex} {stamp} {int(verification)}\n"
        self.assertEqual(kwargs, dict(
            input=expected.encode("ascii"), cwd=str(INSTALL), env=self.allowed,
            stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL,
            timeout=12, creationflags=0x08000000, shell=False, check=False,
        ))
        for private in (KEY, "PRIVATE-PROMPT", "PRIVATE-ANSWER"):
            self.assertNotIn(private, repr(call))

    def test_one_sdk_call_and_one_metadata_receipt_per_turn_same_conversation(self):
        session = self.conversation(conversation_id=CHAT_ID, verification=True)
        self.assertFalse(session.recorded)
        options = dict(model="fugu", stream=False,
                       messages=[{"role": "user", "content": QUESTION}])
        self.chat.return_value.choices.append(choice())
        self.assertIs(session.chat(**options), self.chat.return_value)
        self.chat.assert_called_once_with(**options)
        self.assertTrue(session.recorded)
        self.assertEqual(self.run.call_count, 1)
        self.check_receipt(self.run.call_args, CHAT_ID, verification=True)

        self.clock.return_value = STAMP + 60
        self.assertIs(session.respond(model="fugu", input=QUESTION), self.respond.return_value)
        self.respond.assert_called_once_with(model="fugu", input=QUESTION)
        self.chat.assert_called_once()
        self.assertTrue(session.recorded)
        self.assertEqual(self.run.call_count, 2)
        self.check_receipt(self.run.call_args, CHAT_ID, STAMP + 60, True)

    def test_resumed_uuid_and_new_conversations_default_to_non_verification(self):
        resumed = self.conversation(conversation_id=str(CHAT_ID))
        resumed.respond(input=QUESTION)
        self.check_receipt(self.run.call_args, CHAT_ID)
        first, second = self.conversation(), self.conversation()
        self.assertNotEqual(first.conversation_id, second.conversation_id)
        self.assertNotEqual(first.conversation_id.int, 0)
        first.chat(messages=[])
        self.check_receipt(self.run.call_args, first.conversation_id)

    def test_sdk_exceptions_propagate_once_without_stale_success(self):
        for method, sdk in (("chat", self.chat), ("respond", self.respond)):
            with self.subTest(method=method):
                session = self.conversation()
                request = getattr(session, method)
                request()
                self.assertTrue(session.recorded)
                self.run.reset_mock()
                sdk.reset_mock()
                error = RuntimeError("synthetic SDK failure")
                sdk.side_effect = error
                with self.assertRaises(RuntimeError) as caught:
                    request()
                self.assertIs(caught.exception, error)
                self.assertFalse(session.recorded)
                sdk.assert_called_once()
                self.run.assert_not_called()

    def test_unfinished_or_empty_chat_is_not_recorded(self):
        session = self.conversation()
        for choices in (None, [], [choice("length")], [choice("tool_calls")],
                        [choice("content_filter")], [choice(content=None)],
                        [choice(content=" \n")], [choice(content=["part"])]):
            with self.subTest(choices=choices):
                self.chat.return_value = SimpleNamespace(choices=choices)
                self.chat.reset_mock()
                self.assertIs(session.chat(), self.chat.return_value)
                self.chat.assert_called_once()
                self.assertFalse(session.recorded)
                self.run.assert_not_called()

    def test_only_completed_nonempty_responses_are_recorded(self):
        session = self.conversation()
        session.respond()
        self.run.reset_mock()
        for reply in (response("failed"), response("incomplete"), response("in_progress"),
                      response("cancelled"), response(text=" \t"), response(text=None)):
            with self.subTest(status=reply.status):
                self.respond.reset_mock()
                self.respond.return_value = reply
                self.assertIs(session.respond(), reply)
                self.respond.assert_called_once()
                self.assertFalse(session.recorded)
                self.run.assert_not_called()

    def test_invalid_constructor_inputs_never_reach_sdk(self):
        for url in ("http://api.sakana.ai/v1", "https://api.sakana.ai.invalid/v1",
                    BASE + "/other", BASE + "?test"):
            self.client.base_url = url
            with self.assertRaises(ValueError):
                self.conversation()
        self.client.base_url = BASE
        for key in (None, "", "   ", b"synthetic"):
            self.client.api_key = key
            with self.assertRaises(ValueError):
                self.conversation()
        self.client.api_key = KEY
        for options in (dict(conversation_id=uuid.UUID(int=0)), dict(conversation_id="invalid"),
                        dict(verification=1), dict(verification="true")):
            with self.assertRaises(ValueError):
                self.conversation(**options)
        self.chat.assert_not_called()
        self.respond.assert_not_called()
        self.run.assert_not_called()

    def test_endpoint_and_key_change_block_both_sdk_methods(self):
        for attr, bad in (("base_url", "https://elsewhere.invalid/v1"),
                          ("api_key", "another-fixture"), ("api_key", None)):
            with self.subTest(field=attr):
                self.client.api_key, self.client.base_url = KEY, BASE
                session = self.conversation()
                session.chat()
                self.assertTrue(session.recorded)
                self.chat.reset_mock()
                self.run.reset_mock()
                setattr(self.client, attr, bad)
                for request in (session.chat, session.respond):
                    with self.assertRaises(ValueError):
                        request()
                    self.assertFalse(session.recorded)
                self.chat.assert_not_called()
                self.respond.assert_not_called()
                self.run.assert_not_called()

    def test_streaming_background_and_overrides_blocked_before_any_request(self):
        session = self.conversation()
        for option in ("stream", "background", "extra_headers", "extra_body", "extra_query"):
            for request in (session.chat, session.respond):
                with self.subTest(option=option, method=request.__name__):
                    with self.assertRaises(ValueError):
                        request(**{option: {} if option.startswith("extra_") else True})
                    self.assertFalse(session.recorded)
        self.chat.assert_not_called()
        self.respond.assert_not_called()
        self.run.assert_not_called()

    def test_missing_or_symlinked_executable_never_runs_or_retries(self):
        for self.exists, self.link in ((False, False), (True, True)):
            session = self.conversation()
            self.respond.reset_mock()
            self.assertIs(session.respond(input=QUESTION), self.respond.return_value)
            self.respond.assert_called_once_with(input=QUESTION)
            self.assertFalse(session.recorded)
            self.run.assert_not_called()

    def test_receipt_failure_is_silent_and_never_retries_either_operation(self):
        session = self.conversation()
        session.chat()
        self.assertTrue(session.recorded)
        for failure in (None, OSError(KEY), ValueError(QUESTION),
                        subprocess.TimeoutExpired(["fixture"], 12),
                        subprocess.CalledProcessError(5, ["fixture"])):
            with self.subTest(failure=type(failure).__name__):
                self.run.reset_mock()
                self.chat.reset_mock()
                self.run.side_effect = failure
                self.run.return_value = SimpleNamespace(returncode=1)
                output = StringIO()
                with redirect_stdout(output), redirect_stderr(output):
                    result = session.chat(messages=[{"role": "user", "content": QUESTION}])
                self.assertEqual(output.getvalue(), "")
                self.assertIs(result, self.chat.return_value)
                self.assertFalse(session.recorded)
                self.chat.assert_called_once()
                self.run.assert_called_once()
                self.check_receipt(self.run.call_args, session.conversation_id)


if __name__ == "__main__":
    unittest.main()
