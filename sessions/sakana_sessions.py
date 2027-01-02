"""Optional Windows integration for a Python app using the synchronous OpenAI SDK.

Keep this file next to AIUsageBarSessions.exe. Use one Conversation per logical
chat, or pass the same uuid.UUID as conversation_id when resuming one.
The SDK talks directly to Sakana. No API key, question or answer goes to the
receipt process. An accounting failure never triggers an API retry.
"""
import hashlib
import os
from pathlib import Path
import subprocess
import time
import uuid


class Conversation:
    def __init__(self, client, *, conversation_id=None, verification=False):
        if str(client.base_url).rstrip("/") != "https://api.sakana.ai/v1":
            raise ValueError("Expected the official Sakana API base URL")
        self.client = client
        self.conversation_id = uuid.uuid4() if conversation_id is None else uuid.UUID(str(conversation_id))
        if not self.conversation_id.int or type(verification) is not bool:
            raise ValueError("A nonzero conversation UUID and a boolean verification flag are required")
        self.verification = verification
        self.recorded = False
        self._owner = self._identity()

    def _identity(self):
        key = self.client.api_key
        if not isinstance(key, str) or not key.strip():
            raise ValueError("The app must provide its own Sakana API key")
        return hashlib.sha256(("Sakana\n" + key).encode("utf-8")).hexdigest().upper()

    def _check(self):
        self.recorded = False
        if (str(self.client.base_url).rstrip("/") != "https://api.sakana.ai/v1"
                or self._owner != self._identity()):
            raise ValueError("Start a new conversation after changing account or endpoint")

    def _record(self):
        try:
            stamp = int(time.time())
            receipt = f"AUB1 {self._owner} {self.conversation_id.hex} {stamp} {int(self.verification)}\n"
            exe = Path(__file__).resolve().with_name("AIUsageBarSessions.exe")
            if not exe.is_file() or exe.is_symlink():
                return
            env = {k: os.environ[k] for k in ("SystemRoot", "WINDIR", "USERPROFILE", "LOCALAPPDATA",
                                              "APPDATA", "TEMP", "TMP") if k in os.environ}
            self.recorded = subprocess.run(
                [str(exe), "--sakana-receipt-v1"], input=receipt.encode("ascii"),
                stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, cwd=str(exe.parent),
                env=env, timeout=12, creationflags=subprocess.CREATE_NO_WINDOW,
                check=False, shell=False,
            ).returncode == 0
        except (OSError, ValueError, AttributeError, subprocess.SubprocessError):
            self.recorded = False

    def _request(self, options):
        self._check()
        if options.get("stream") or options.get("background"):
            raise ValueError("Use a synchronous non-streaming request")
        if any(name in options for name in ("extra_headers", "extra_body", "extra_query")):
            raise ValueError("Custom request overrides are not supported")

    def chat(self, **options):
        """Same keyword arguments as client.chat.completions.create, without streaming."""
        self._request(options)
        response = self.client.chat.completions.create(**options)
        if any(x.finish_reason == "stop" and isinstance(x.message.content, str)
               and x.message.content.strip() for x in (response.choices or [])):
            self._record()
        return response

    def respond(self, **options):
        """Same keyword arguments as client.responses.create, without streaming."""
        self._request(options)
        response = self.client.responses.create(**options)
        if response.status == "completed" and (response.output_text or "").strip():
            self._record()
        return response
