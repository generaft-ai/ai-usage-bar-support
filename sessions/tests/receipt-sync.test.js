// Optional Node.js test. Only synthetic MIME trees; no credentials or Gmail calls.
'use strict';
const fs=require('node:fs'),path=require('node:path'),assert=require('node:assert/strict');
const sync=require('node:vm').runInNewContext(fs.readFileSync(path.join(__dirname,'../receipt-sync.js'),'utf8'));
const now=new Date(),date=now.toLocaleDateString('en-US',{month:'long',day:'numeric',year:'numeric',timeZone:'UTC'});
function msg(domain,company,tier,mark='$',payment='10.00') {
  const id='TEST-0001';
  const headers=[['from','test@'+domain],['authentication-results','mx.google.com; dkim=pass header.i=@'+domain],
     ['subject','Your receipt from '+company+' #'+id]].map(([name,value])=>({name,value}));
  return {payload:{mime_type:'text/plain',headers,body:{content:'Receipt from '+company+' Paid on '+date+' Receipt #'+id+' '+tier+' Qty 1 Total '+mark+payment+' Amount paid '+mark+payment}}};
}
(async()=>{
 const sample=()=>msg('stripe.com','Sakana AI K.K.','Standard');
 const fixtures=[sample(),msg('mail.anthropic.com','Anthropic, PBC','Claude Pro'),msg('stripe.com','NOVASCENT PRIVATE LIMITED','Kimi - Membership Plan'),
 msg('stripe.com','OpenAI','ChatGPT Plus','JPY','1,000'),msg('x.ai','xAI','SuperGrok'),msg('google.com','Google','Google AI Pro')];
 const ok=await sync(null,fixtures);
 assert.equal(ok.map(v=>v.provider).join('/'),'Sakana/Claude Code/Kimi/Codex/Grok/Antigravity');
 assert.equal(ok[3].currency,'JPY');assert.equal(ok[3].amount,'1000');
 const bad=Array.from({length:11},sample);
 bad[0].payload.headers[0].value='support@stripe.com.example.org';
 bad[1].payload.headers[1].value='mx.google.com; dkim=fail header.i=@stripe.com';
 bad[2].payload.body.content+=' Refund';
 bad[3].payload.headers[2].value='Your receipt from Sakana AI K.K. #TEST-0002';
 bad[4].payload.body.content+=' CAD';
 bad[5].payload.body.content+=' Amount paid $12.00';
 bad[6].payload.body.content=bad[6].payload.body.content.replace('Amount paid','Amount due');
 bad[7].payload.body.content+=' API credits';
 bad[8].payload.mime_type='text/html';
 bad[9].payload.body.content=bad[9].payload.body.content.replace('10.00 Amount paid $10.00','10.00 Amount paid $-1');
 bad[10].payload.body.content+=' CNY';
 assert.ok((await sync(null,bad)).every(v=>v===null));
 const mock={mcp__codex_apps__gmail_search_email_ids:async()=>({structuredContent:{message_ids:['1','2']}}),
    mcp__codex_apps__gmail_batch_read_email:async()=>({structuredContent:{responses:[sample(),sample()]}}),
    exec_command:async({cmd})=>{assert.ok(!cmd.includes('TEST-0001') && !cmd.includes('@stripe.com'));return {exit_code:0,output:'synced'};}};
 assert.equal((await sync(mock)).receipts,1);
 mock.mcp__codex_apps__gmail_search_email_ids=async()=>({structuredContent:{message_ids:['1'],next_page_token:'bad'}});
 await assert.rejects(sync(mock),/limit reached/);
 console.log('Receipts: provider, currency, authenticity, rejection and deduplication fixtures passed.');
})().catch(e=>{console.error(e);process.exitCode=1;});
