namespace UsageSessions
{
    internal static class MuseNavigation
    {
        // Only open the official navigation toggle and its one Settings menu item.
        // No synthetic keyboard input, form submission or chat controls.
        internal const string Script=@"(() => {
            if(window!==top || !['https://muse.ai','https://www.muse.ai'].includes(location.origin) || location.pathname!=='/')return 'away';
            const visible=e=>e.getClientRects().length && !e.closest('[hidden],[aria-hidden=true],[inert],article,form[hidden],[role=log],[role=feed],[contenteditable=true]') &&
                (!e.checkVisibility || e.checkVisibility({checkOpacity:true,checkVisibilityCSS:true}));
            if([...document.querySelectorAll('input[type=password],input[type=email],input[type=tel],input[autocomplete=username],input[autocomplete=one-time-code]')].some(visible))return 'login';
            if([...document.querySelectorAll('h2,[role=heading]')].some(e=>visible(e) &&
                /^(ログインまたはアカウントを作成|(?:log in|sign in) or (?:create (?:an )?account|sign up))$/i.test(e.innerText.trim())))return 'login';
            const dialogs=[...document.querySelectorAll('[role=dialog],dialog[open]')].filter(visible);
            if(dialogs.length){
                const headings=[...dialogs[0].querySelectorAll('h2,[role=heading]')].filter(visible).map(e=>e.innerText.trim());
                // The public landing screen can show a sign-in dialog before
                // any input fields. Never interact with its sign-in controls.
                if(headings.some(s=>/^(ログインまたはアカウントを作成|ログイン|(?:log in|sign in)(?: or (?:create (?:an )?account|sign up))?)$/i.test(s)))return 'login';
                return dialogs.length===1 && headings.some(s=>/^(設定|Settings)$/i.test(s)) &&
                    headings.some(s=>/^(一般|General)$/i.test(s)) && headings.some(s=>/^(利用状況|Usage)$/i.test(s))?'usage':'dialog';
            }
            const menu=[...document.querySelectorAll('button[aria-haspopup=menu]')].filter(e=>visible(e) && !e.disabled && !e.closest('form') &&
                /^(設定|Settings)$/i.test(e.getAttribute('aria-label')||e.title||'') && e.getBoundingClientRect().left<110);
            if(menu.length!==1)return 'idle';
            const trigger=menu[0];
            if(trigger.getAttribute('aria-expanded')==='false'){
                const retries=window.__sessionsMenuTries||0;
                if(retries>=3 || window.__sessionsSettingsOpened)return 'waiting';
                window.__sessionsMenuTries=retries+1;
                trigger.dispatchEvent(new PointerEvent('pointerdown',{bubbles:true,cancelable:true,button:0,pointerType:'mouse',isPrimary:true}));
                return 'menu';
            }
            if(trigger.getAttribute('aria-expanded')!=='true')return 'idle';
            const items=[...document.querySelectorAll('[role=menu] [role=menuitem]')].filter(e=>visible(e) && !e.closest('form') &&
                 e.getAttribute('aria-disabled')!=='true' && /^(設定|Settings)(?:\s*(?:Ctrl|⌘)\s*\+?\s*,)?$/i.test(e.innerText.trim()));
            if(items.length!==1 || window.__sessionsSettingsOpened)return 'waiting';
            window.__sessionsSettingsOpened=true;
            items[0].click();
            return 'settings';
        })()";
    }
}
