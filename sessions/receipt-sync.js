// AI Usage Bar Sessions / optional local Codex + Gmail bridge.
// Run inside Codex functions.exec only. Reads payment messages, never follows links,
// loads attachments or sends email. Keeps no sender, email identifier, or raw text.
(async function sync(tools,fixtures) {
    'use strict';
    const last=new Date();
    const query='newer_than:112d -in:trash -in:spam {from:stripe.com from:anthropic.com from:claude.com from:claude.ai from:openai.com from:chatgpt.com from:x.ai from:grok.com from:kimi.com from:moonshot.ai from:sakana.ai from:google.com} {subject:receipt subject:領収書 subject:ご注文 subject:お支払い完了} {Sakana Anthropic ChatGPT OpenAI Claude Kimi Moonshot SuperGrok Grok xAI Antigravity "Google AI"}';
    function plain(part) {
        if(!part||part.filename)return '';
        if(part.mime_type==='text/plain')return part.body?.content||'';
        for(const child of part.parts||[]){const text=plain(child);if(text)return text;}
        return '';
    }
    function parse(x) {
        const get=h=>(x.payload?.headers||[]).find(v=>v.name?.toLowerCase()===h)?.value||'';
        const domain=(get('from').toLowerCase().match(/@([a-z0-9.-]+)>?\s*$/)||[])[1];
        const auth=get('authentication-results').toLowerCase();
        const signed=auth.split(';').some(s=>/\bdkim=pass\b/.test(s)&&[...s.matchAll(/\bheader\.[di]=@?([a-z0-9.-]+)/g)].some(m=>domain===m[1] || domain?.endsWith('.'+m[1])));
        if(!/^mx\.google\.com\s*;/i.test(auth)||!signed||!domain)return null;
        const sub=get('subject').trim();
        const body=plain(x.payload).slice(0,40000).replace(/https?:\/\/\S+/gi,' ').replace(/\s+/g,' ');
        if(!body || /fail|declin|refund|revers|payment due|返金|取消|失敗|取り消|credit top.up|API credits/i.test(sub+' '+body.slice(0,1000)))return null;
        let provider='',tier='';
        const who=(sub.match(/^(?:Your )?receipt from ([^#]+)\s*#[\w-]+$/i)||[])[1]?.trim().toLowerCase()||'';
        const at=(...ds)=>ds.some(d=>domain===d||domain.endsWith('.'+d));
        if(at('stripe.com','anthropic.com','claude.com','claude.ai')&&/^anthropic(,? pbc)?\.?$/.test(who)&&/\bClaude (?:Pro|Max|Team|Ultra|Enterprise|Code)\b/i.test(body)){
            provider='Claude Code';tier=(body.match(/\bClaude (Pro|Max|Team|Ultra|Enterprise)\b/i)||[])[1]||'';
        } else if(at('stripe.com','openai.com','chatgpt.com')&&/^openai(?:,? (?:llc|inc\.?|l\.l\.c\.|ireland limited|opco,? llc))?$/.test(who)&&/\bChatGPT\b/i.test(body)) {
            provider='Codex';tier=(body.match(/\bChatGPT (Plus|Pro|Team|Business|Go|Enterprise)\b/i)||[])[1]||'';
        } else if(at('stripe.com','x.ai','grok.com')&&/^(?:x\.?ai|x\.ai corp\.?|grok|xai corp\.?|x\.ai llc)$/.test(who)&&/\bSuperGrok\b/i.test(body)) {
            provider='Grok';tier=/SuperGrok Heavy/i.test(body)?'SuperGrok Heavy':'SuperGrok';
        } else if(at('stripe.com','sakana.ai')&&/^sakana ai(?: k\.k\.)?$/.test(who)&&/sakana ai/i.test(body)) {
            provider='Sakana';tier=(body.match(/\b(Standard|Pro|Max) Qty\b/i)||[])[1]||'';
            if(!tier)return null;
        } else if(at('stripe.com','kimi.com','moonshot.ai')&&/^(?:novascent private limited|moonshot ai|kimi)$/.test(who)&&/\bKimi\b/i.test(body)) {
            provider='Kimi';tier=(body.match(/\bKimi (?:- )?(Andante|Moderato|Allegretto|Allegro|Vivace|Presto|Adagio|Membership Plan|Pro|Plus|Max|Team)\b/i)||[])[1]||'';
        } else if(at('google.com')&&/^(google|google llc|google asia pacific pte\. ltd\.)$/.test(who)&&/\bGoogle AI (Pro|Ultra|Plus)\b/i.test(body)) {
            provider='Antigravity';tier=body.match(/\bGoogle AI (Pro|Ultra|Plus)\b/i)[0];
        } else return null;
        const date=body.match(/\bPaid on ([a-z]+ \d{1,2}, 20\d{2})\b/i);
        const key=body.match(/\bReceipt #([A-Z0-9-]{5,45})\b/i);
        if(!date||!key||!sub.toLowerCase().endsWith('#'+key[1].toLowerCase()))return null;
        const paid=new Date(date[1]+' 12:00:00 UTC');
        if(!Number.isFinite(paid.getTime())||paid-last>86400000||last-paid>116*86400000)return null;
        const amounts=[...body.matchAll(/\bAmount paid\s*(USD|US\$|\$|JPY|¥)\s*((?:\d{1,3}(?:,\d{3})+|\d+)(?:\.\d{1,2})?)(?![\d.,])/gi)];
        if(amounts.length!==1)return null;
        const currency=/JPY|¥/i.test(amounts[0][1])?'JPY':'USD';
        if(/\b(CNY|RMB|CNH)\b|人民元|人民币/i.test(body) || (currency==='USD'&&/\b(CAD|SGD|HKD|AUD|NZD|TWD|MXN|ARS|CLP|COP)\b/i.test(body)))return null;
        const amount=amounts[0][2].replace(/,/g,'');
        if(!/^\d{1,9}(?:\.\d{1,2})?$/.test(amount)||currency==='JPY'&&amount.includes('.'))return null;
        const day=paid.toISOString().slice(0,10);
        if(!/^[a-zA-Z0-9 .+-]{0,36}$/.test(tier))tier='';
        return {provider,day,amount,currency,tier,key:provider+'|'+key[1].toLowerCase()};
    }
    if(fixtures)return fixtures.map(parse);
    const ids=[],pages=new Set();let page;
    do {
        const r=await tools.mcp__codex_apps__gmail_search_email_ids({query,max_results:60,...(page?{next_page_token:page}:{})});
        if(r.isError||!Array.isArray(r.structuredContent?.message_ids))throw Error('Gmail search unavailable');
        ids.push(...r.structuredContent.message_ids);page=r.structuredContent.next_page_token;
        if(ids.length>240 || (page && (!r.structuredContent.message_ids.length || pages.has(page))))throw Error('Receipt limit reached');
        if(page)pages.add(page);
    }while(page);
    const paid=new Map();
    for(let i=0;i<ids.length;i+=8) {
        const chunk=ids.slice(i,i+8);
        const r=await tools.mcp__codex_apps__gmail_batch_read_email({message_ids:chunk});
        const msgs=r.structuredContent?.responses;
        if(r.isError||!msgs||msgs.length!==chunk.length)throw Error('Gmail read incomplete');
        for(const x of msgs) {
            if(!x?.payload)throw Error('Incomplete message');
            const receipt=parse(x);
            if(!receipt)continue;
            if(paid.has(receipt.key)&&JSON.stringify(paid.get(receipt.key))!==JSON.stringify(receipt))throw Error('Receipt conflict');
            paid.set(receipt.key,receipt);
        }
    }
    const lines=[last.toISOString(),...[...paid.values()].map(x=>[x.day,x.provider,x.currency,x.amount,x.tier||'-'].join('|'))];
    if(lines.some(line=>!/^[A-Za-z0-9: .|+-]+$/.test(line)))throw Error('Unexpected format');
    const payload=lines.join('\n');
    if(payload.length>12000)throw Error('Too many receipts');
    const script="$ErrorActionPreference='Stop';$root=Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'AIUsageBar\\Sessions';"+
        "if(-not (Test-Path -LiteralPath $root -PathType Container)){throw 'Start Sessions first'};"+
        "for($p=Get-Item -LiteralPath $root;$null -ne $p;$p=$p.Parent){if(($p.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0){throw 'Unexpected link'}};"+
        "$path=Join-Path $root 'receipt-cache.bin';$tmp=Join-Path $root ([guid]::NewGuid().ToString('N')+'.tmp');"+
        "$bytes=[System.Text.Encoding]::UTF8.GetBytes('"+payload+"');"+
        "$sealed=[System.Security.Cryptography.ProtectedData]::Protect($bytes,$null,[System.Security.Cryptography.DataProtectionScope]::CurrentUser);"+
        "$fs=[IO.File]::Open($tmp,'CreateNew','Write','None');try{$fs.Write($sealed,0,$sealed.Length);$fs.Flush($true)}finally{$fs.Dispose()};"+
        "if([IO.File]::Exists($path)){if((Get-Item -LiteralPath $path).Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'Unexpected link'};[IO.File]::Replace($tmp,$path,$tmp+'.old');[IO.File]::Delete($tmp+'.old')}else{[IO.File]::Move($tmp,$path)}; 'synced'";
    const result=await tools.exec_command({cmd:script,max_output_tokens:20});
    if(result.exit_code!==0||result.output.trim()!=='synced')throw Error('Local protected storage unavailable');
    return {receipts:paid.size,providers:[...new Set([...paid.values()].map(x=>x.provider))],status:'synced'};
})
