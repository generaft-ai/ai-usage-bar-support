'use strict';
// Run with node tests/interface.test.cjs. Source-only checks, no user data or network.
const assert = require('node:assert/strict');
const fs = require('node:fs'), path = require('node:path');
const src = path.join(__dirname,'..','src');
const code = Object.fromEntries(fs.readdirSync(src).filter(x=>x.endsWith('.cs')).map(
  f=>[path.basename(f,'.cs'),fs.readFileSync(path.join(src,f),'utf8')]));
for (const [name,text] of Object.entries(code)) {
  assert.doesNotMatch(text,/\.\s*ShowDialog\s*\(|\bMessageBox\s*\.\s*Show\s*\(/,name+' opens a separate dialog');
}
const list = key=>JSON.parse('['+code.Home.match(new RegExp(key+'=\\{([^}]*)\\}'))[1]+']');
const ids=list('navIds');
for (const key of ['navTitles','navIcons']) assert.equal(list(key).length,ids.length);
assert.equal(new Set(ids).size,ids.length);
const guide=[...code.EasyTools.matchAll(/\bAddOption\("([^"]+)"/g)].map(m=>m[1]);
assert.equal(new Set(guide).size,guide.length);
const match = code.Home + code.EasyTools + code.Window + code.GuideActions;
for (const id of new Set([...ids,...guide])) {
  assert.match(match,new RegExp('(?:case\\s+|(?:target|id|pageName)\\s*==\\s*)"'+id+'"'),'no destination for '+id);
}
assert.match(code.Inside,/page\.TopLevel=false/);
assert.match(code.Inside,/Keys\.Escape/);
assert.match(code.Inside,/new LocalPicker\(picker\)/);
assert.match(code.Studio,/FormClosing.*draft\.Modified/);
assert.match(code.Continuity,/box\.Text!=original/);
console.log('Single-window route checks passed for '+ids.length+' navigation entries and '+guide.length+' guide entries.');

const lessons=[...code.GuideLessons.matchAll(/new GuideLesson\("([^"]+)"/g)].map(m=>m[1]);
assert.equal(lessons.length,10);
assert.equal(new Set(lessons).size,lessons.length);
for (const id of [...guide,...lessons]) {
  assert.match(code.GuideActions,new RegExp('case "'+id+'"'),'missing guide action '+id);
}
const prepare=code.Studio.split('void Prepare(){')[1].split('internal static bool Review(')[0];
assert.match(prepare,/if\(practice\)\{[^{}]*return;\s*\}/);
assert.ok(prepare.indexOf('if(practice)')<prepare.indexOf('if(Review('));
for(const part of [code.Guide,code.GuideActions,code.GuideIntent,code.GuideLocalAI]){
  assert.doesNotMatch(part,/Dispatch\.Queue|Process\.Start|SendKeys|MailApp\.sendEmail/);
}
assert.match(code.GuideLocalAI,/127\.0\.0\.1:11434/);
assert.match(code.GuideLocalAI,/AllowAutoRedirect=false/);
assert.match(code.GuideLocalAI,/req\.Proxy=null/);
console.log('Guided walkthrough, practice and allowed action routes passed.');
