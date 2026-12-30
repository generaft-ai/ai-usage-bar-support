'use strict';
// Offline fixtures. Only reads Code.gs. No Google accounts, HTTP, or real mail.
const vm = require('node:vm');
const fs = require('node:fs');
const path = require('node:path');
const crypto = require('node:crypto');
const assert = require('node:assert/strict');
const program = fs.readFileSync(path.join(__dirname,'Code.gs'),'utf8');
const sha = s => crypto.createHash('sha256').update(s, 'utf8').digest('hex');
const OWNER = 'owner@example.invalid';
const DEPLOYMENT = 'Synthetic-Deployment_Identifier_for_tests';
const URL = 'https://script.google.com/macros/s/' + DEPLOYMENT + '/exec';
const HOUR = 3600000;
const DAY = 24*HOUR;
const b64 = s => Buffer.from(s,'utf8').toString('base64');
const signed = buf => Array.from(buf, v => v >= 128 ? v-256 : v);
let checks = 0;
function fixture() {
  const props = new Map();
  const triggers = [];
  const sent = [];
  const conf = {now:1700000000000,active:OWNER,owner:OWNER,url:URL,quota:100,fail:false,busy:false};
  let held = false;
  const lock = {
    tryLock(){ if (conf.busy || held) return false; held=true;return true; },
    waitLock(){ assert.equal(this.tryLock(),true); },
    releaseLock(){ assert.equal(held,true);held=false; }
  };
  const store = {
    getProperty:k=>props.get(k) || null,
    getProperties:()=>Object.fromEntries(props),
    setProperty(k,v) {
      assert.equal(held,true);
      assert.ok(Buffer.byteLength(v,'utf8')<=9*1024);
      props.set(k,v);
      return this;
    },
    deleteProperty(k){ assert.equal(held,true); props.delete(k);return this; }
  };
  const context = vm.createContext({
    PropertiesService:{getScriptProperties:()=>store},
    LockService:{getScriptLock:()=>lock},
    MailApp:{
      getRemainingDailyQuota:()=>conf.quota,
      sendEmail(m) {
        assert.equal(held,true);
        if(conf.fail)throw new Error('offline test failure');
        sent.push(m);
      }
    },
    Date:{now:()=>conf.now},
    Session:{
      getActiveUser:()=>({getEmail:()=>conf.active}),
      getEffectiveUser:()=>({getEmail:()=>conf.owner})
    },
    Utilities:{
      DigestAlgorithm:{SHA_256:'sha256'},Charset:{UTF_8:'utf8'},
      getUuid:()=>crypto.randomUUID(),
      computeDigest:(alg,s,enc)=>signed(crypto.createHash(alg).update(s,enc).digest()),
      base64Encode:b=>Buffer.from(b).toString('base64'),
      base64Decode:s=>signed(Buffer.from(s,'base64')),
      base64EncodeWebSafe:b=>Buffer.from(b).toString('base64url'),
      base64DecodeWebSafe:s=>signed(Buffer.from(s,'base64url'))
    },
    ScriptApp:{
      getService:()=>({getUrl:()=>conf.url}),
      getProjectTriggers:()=>triggers,
      newTrigger:name=>({
        timeBased(){return this;},
        everyHours(n){assert.equal(n,1);return this;},
        create(){triggers.push({getHandlerFunction:()=>name});}
      })
    },
    ContentService:{
      MimeType:{JSON:'application/json'},
      createTextOutput:s=>({body:s,setMimeType(type){this.type=type;return this;}})
    },
    HtmlService:{createHtmlOutput:s=>s}
  });
  vm.runInContext(program,context,{filename:'Code.gs'});
  function post(r,type='application/json; charset=utf-8',queryString=''){
    const contents=typeof r === 'string' ? r : JSON.stringify(r);
    const out=context.doPost({postData:{type,contents},queryString});
    assert.equal(held,false);
    assert.equal(out.type,'application/json');
    checks++;
    return JSON.parse(out.body);
  }
  function setup(){
    assert.equal(context.setup(),undefined);
    assert.equal(held,false);
    const admin=props.get('AUB_ADMIN');
    assert.match(admin,/^[a-f0-9]{64}$/);
    return admin;
  }
  return {context,post,setup,conf,props,triggers,sent};
}
const modulus=Buffer.alloc(256, 0x91).toString('base64url');
const claim='1'.repeat(64),read='2'.repeat(64),write='3'.repeat(64),wrong='4'.repeat(64);
const id='abcd'.repeat(8);
const to='team+member@example.invalid';
const blob=b64('opaque demonstration bytes');
const next=b64('replacement bytes');
const max=Buffer.alloc(5250,0xfa).toString('base64');
const invite=admin=>({op:'invite',admin,id,claim,read,to,pub:modulus});
const accept={op:'accept',claim,id,write,days:7,blob};
const get={op:'get',read,id};
const put={op:'put',id,write,blob:next};
const preview={op:'preview',id,claim};
const stop={op:'stop',id,write};
const remove={op:'remove',id,read};
const OK={ok:true};
const error=(actual,reason='invalid')=>assert.deepEqual(actual,{ok:false,error:reason});
{
  const {context,post,setup,conf,props,triggers,sent}=fixture();
  conf.active='';
  assert.throws(setup,/Editor owner only/);
  assert.equal(props.size,0);
  conf.active=OWNER;
  const admin=setup();
  assert.equal(setup(),admin);
  assert.equal(triggers.length,1);
  conf.active='';
  const create=invite(admin);
  const ping={op:'ping',admin};
  assert.deepEqual(post(ping),{ok:true,owner:OWNER});
  for(const bad of [
    null, '{}','[1]','{','NaN',' '.repeat(8193),{op:'constructor'},{op:'__proto__'},
    {...ping,admin:wrong},{...ping,admin:{}},{...ping,detail:true},
    '{"op":"ping","op":"ping","admin":"'+admin+'"}',
    '{"op":"ping","admin":"'+admin+'","__proto__":{}}',
    {...create,admin:wrong},{...create,pub:modulus.substring(1)},{...create,pub:'A'.repeat(342)},
    {...create,pub:modulus+'=='},{...create,id:'A'.repeat(32)},{...create,read:claim},
    {...create,claim:admin},{...create,claim:'na'},{...create,claim:read},
    {...create,subject:'not allowed'}, {...create,read:read+'\n'}
  ])error(post(bad));
  for(const bad of ['a@b.invalid,b@c.invalid','a@b.invalid\nbcc:someone','あ@b.invalid','x@.invalid',
                    'x@-x.invalid','x@ex.invalid/','x@ex.invalid\n','first last@example.invalid',
                    'a..b@example.invalid','a'.repeat(65)+'@example.invalid','a@ex..invalid','x@y.a'])
    error(post({...create,to:bad}));
  error(post(create,'text/plain'));
  error(post(create,'application/json','action=invite'));
  conf.url=URL.replace('/exec','/dev');
  error(post(create));
  conf.url=URL;
  conf.busy=true;
  error(post(create),'busy');
  conf.busy=false;
  conf.quota=0;
  error(post(create),'quota');
  conf.quota=100;
  conf.fail=true;
  error(post(create),'mail');
  conf.fail=false;
  assert.equal(sent.length,0);
  error(post(get),'expired');
  assert.deepEqual(post(create),OK);
  error(post(create),'claimed');
  assert.equal(sent.length,1);
  const message=sent[0];
  assert.deepEqual(Object.keys(message).sort(),['body','htmlBody','subject','to']);
  assert.equal(message.to,to);
  const expected='https://generaft-ai.github.io/ai-usage-bar-support/join/#'+
    [DEPLOYMENT,id,claim,sha(modulus)].join('.');
  assert.ok(message.body.includes(expected));
  assert.ok(message.htmlBody.includes('href="'+expected+'"'));
  for (const s of [admin,read,modulus])assert.ok(!JSON.stringify(message).includes(s));
  const html=context.doGet({queryString:'action=accept&id='+id});
  for(const s of [to,OWNER,claim,read,admin,id,modulus])assert.ok(!html.includes(s));
  const record=()=>props.get('AUB_PAIR_'+id);
  for(const s of [admin,claim,read,to,OWNER])assert.ok(!record().includes(s));
  const before=record();
  error(post({...preview,claim:read}));
  error(post({...get,read:claim}));
  error(post({...remove,read:claim}));
  error(post(put));
  error(post(stop));
  assert.deepEqual((({until,...data})=>{assert.match(until,/^[0-9]{13}$/);return data})(post(get)),{ok:true,state:'waiting',blob:''});
  for(let i=0;i<2;i++)assert.deepEqual(post(preview),{ok:true,owner:OWNER,pub:modulus});
  for(const wrongBlob of ['', 'abc', 'A!AA','AA=A','AA==\n','AB==','AA--',null,[],max+'AAAA'])
    error(post({...accept,blob:wrongBlob}));
  for(const changes of [{days:0},{days:31},{days:'7'},{claim:wrong},{write:read},{write:claim},{write:admin}])
    error(post({...accept,...changes}));
  assert.equal(record(),before);
  assert.deepEqual(post(accept),OK);
  const accepted=record();
  for(const secret of [claim,read,write,to,OWNER,modulus,'claim'])assert.ok(!accepted.includes(secret));
  assert.deepEqual((({until,...data})=>{assert.match(until,/^[0-9]{13}$/);return data})(post(get)),{ok:true,state:'active',blob});
  assert.deepEqual(post({...accept,days:30,blob:next}),OK);
  error(post({...accept,write:wrong}),'claimed');
  error(post(preview),'claimed');
  error(post({...get,read:write}));
  error(post({...put,write:read}));
  error(post({...stop,write:read}));
  error(post({...remove,read:write}));
  assert.equal(record(),accepted);
  assert.deepEqual(post({...put,blob:max}),OK);
  assert.equal(post(get).blob,max);
  assert.deepEqual(post(put),OK);
  assert.deepEqual((({until,...data})=>{assert.match(until,/^[0-9]{13}$/);return data})(post(get)),{ok:true,state:'active',blob:next});
  assert.deepEqual(post(stop),OK);
  assert.deepEqual(post(stop),OK);
  assert.deepEqual((({until,...data})=>{assert.match(until,/^[0-9]{13}$/);return data})(post(get)),{ok:true,state:'stopped',blob:''});
  assert.ok(!record().includes(next));
  error(post(put),'expired');
  error(post(accept),'claimed');
  conf.now+=DAY;
  context.sweep_();
  assert.equal(record(),undefined);
  error(post(get),'expired');
}
{
  const {post,setup,conf,props}=fixture();
  const admin=setup();
  assert.deepEqual(post(invite(admin)),OK);
  conf.now+=2*DAY;
  error(post(preview),'expired');
  assert.deepEqual(post(invite(admin)),OK);
  assert.deepEqual(post({...accept,days:30}),OK);
  for(let i=0;i<60;i++)assert.deepEqual(post({...put,blob:b64('new '+i)}),OK);
  error(post(put),'quota');
  conf.now+=HOUR;
  assert.deepEqual(post(put),OK);
  conf.now+=30*DAY-HOUR;
  error(post(get),'expired');
  assert.deepEqual(post(invite(admin)),OK);
  assert.deepEqual(post(accept),OK);
  assert.deepEqual(post(remove),OK);
  assert.ok(!props.has('AUB_PAIR_'+id));
  error(post(put),'expired');
}
{
  const {post,setup,conf,sent}=fixture();
  const admin=setup();
  const serial=i=>i.toString(16).padStart(32,'0');
  for(let i=0;i<24;i++)assert.deepEqual(post({...invite(admin),id:serial(i)}),OK);
  error(post(invite(admin)),'full');
  assert.deepEqual(post({...remove,id:serial(0)}),OK);
  error(post(invite(admin)),'quota');
  assert.equal(sent.length,24);
  conf.now+=DAY;
  assert.deepEqual(post(invite(admin)),OK);
}
console.log('Relay offline fixtures passed ('+checks+' mock POSTs). No mail sent.');
