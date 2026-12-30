// Dedicated Apps Script project, one owner, V8 runtime. Only the owner may
// edit this project. Deploy /exec as that owner. No Drive or inbox access.
// Run setup() once in the editor, then read AUB_ADMIN in Project Settings.
// Do not put the admin token in code, links, logs, or a shared document.
const ADMIN_ = 'AUB_ADMIN';
const ATTEMPTS_ = 'AUB_SEND_TIMES';
const PREFIX_ = 'AUB_PAIR_';
const HOUR_ = 3600000;
const DAY_ = 24 * HOUR_;
const LIMIT_ = 24;
const JOIN_ = 'https://generaft-ai.github.io/ai-usage-bar-support/join/#';

function setup() {
  // Guard even if a visitor attempts to invoke this via google.script.run.
  const owner = Session.getEffectiveUser().getEmail();
  if (!owner || Session.getActiveUser().getEmail() !== owner) throw new Error('Editor owner only');
  MailApp.getRemainingDailyQuota();
  const lock = LockService.getScriptLock();
  lock.waitLock(5000);
  try {
    const store = PropertiesService.getScriptProperties();
    if (!store.getProperty(ADMIN_)) {
      const seed = Utilities.getUuid() + Utilities.getUuid() + Utilities.getUuid();
      store.setProperty(ADMIN_, digest_(seed));
    }
    if (!ScriptApp.getProjectTriggers().some(t => t.getHandlerFunction() === 'sweep_')) {
      ScriptApp.newTrigger('sweep_').timeBased().everyHours(1).create();
    }
  } finally {
    lock.releaseLock();
  }
}

function digest_(s) {
  return Utilities.computeDigest(Utilities.DigestAlgorithm.SHA_256, s, Utilities.Charset.UTF_8)
    .map(v => ('0' + (v & 255).toString(16)).slice(-2)).join('');
}
function hex_(v) {
  return typeof v === 'string' && v.length === 64 && /^[0-9a-f]{64}$/.test(v);
}
function same_(x, y) {
  if (!hex_(x) || !hex_(y)) return false;
  let diff = 0;
  for (let n = 0; n < 64; n++) diff |= x.charCodeAt(n) ^ y.charCodeAt(n);
  return diff === 0;
}
function pass_(id, token) {
  return digest_('aub-pair-v1/' + id + '/' + token);
}
function email_(s) {
  if (typeof s !== 'string' || s.length > 254 || /[^!-~]/.test(s)) return false;
  const parts = s.split('@');
  if (parts.length !== 2 || parts[0].length > 64) return false;
  const labels = parts[1].split('.');
  return /^[A-Za-z0-9_+'-]+(?:\.[A-Za-z0-9_+'-]+)*$/.test(parts[0]) &&
    labels.length >= 2 && labels.every(l => /^[A-Za-z0-9](?:[-A-Za-z0-9]{0,61}[A-Za-z0-9])?$/.test(l)) &&
    /^[a-zA-Z]{2,63}$/.test(labels[labels.length - 1]);
}
function key_(pub) {
  if (typeof pub !== 'string' || pub.length !== 342 || !/^[a-zA-Z0-9_-]+$/.test(pub)) return false;
  const bytes = Utilities.base64DecodeWebSafe(pub + '==');
  return bytes.length === 256 && (bytes[0] & 128) !== 0 && (bytes[255] & 1) === 1 &&
    Utilities.base64EncodeWebSafe(bytes).replace(/=+$/, '') === pub;
}
function blob_(s) {
  return typeof s === 'string' && s.length > 0 && s.length <= 7000 && s.length % 4 === 0 &&
    /^[A-Za-z0-9+/]+={0,2}$/.test(s) && Utilities.base64Encode(Utilities.base64Decode(s)) === s;
}
function fail_(error) { return {ok:false, error:error || 'invalid'}; }
function parse_(event) {
  const data = event && event.postData;
  if (!data || event.queryString || typeof data.type !== 'string' ||
      !/^application\/json(?:\s*;\s*charset\s*=\s*"?utf-8"?)?$/i.test(data.type)) return null;
  const raw = data.contents;
  if (typeof raw !== 'string' || !raw.length || raw.length > 8192 ||
      /[^\x20-\x7e\r\n\t]/.test(raw)) return null;
  const r = JSON.parse(raw);
  if (!r || Array.isArray(r) || typeof r !== 'object' || typeof r.op !== 'string') return null;
  const schema = {
    ping:'admin', invite:'admin id claim read to pub', preview:'id claim',
    accept:'id claim write days blob', put:'id write blob', get:'id read',
    stop:'id write', remove:'id read'
  };
  if (!Object.prototype.hasOwnProperty.call(schema, r.op)) return null;
  const fields = ('op ' + schema[r.op]).split(' ');
  // This protocol is deliberately flat. Also reject duplicate JSON keys.
  const sansStrings = raw.replace(/"(?:[^"\\]|\\.)*"/g, '');
  if (Object.keys(r).length !== fields.length || !fields.every(k => Object.prototype.hasOwnProperty.call(r, k)) ||
      (sansStrings.match(/:/g) || []).length !== fields.length) return null;
  for (const k of fields) {
    if (k === 'id' && !(typeof r.id === 'string' && r.id.length === 32 && /^[a-f0-9]{32}$/.test(r.id))) return null;
    if (['admin','claim','read','write'].indexOf(k) >= 0 && !hex_(r[k])) return null;
  }
  if (r.op === 'invite' && (!email_(r.to) || !key_(r.pub) || same_(r.read,r.claim) ||
      same_(r.admin,r.read) || same_(r.admin,r.claim))) return null;
  if (r.op === 'accept' && ((r.days !== 7 && r.days !== 30) || same_(r.claim,r.write))) return null;
  if ((r.op === 'put' || r.op === 'accept') && !blob_(r.blob)) return null;
  return r;
}

function clean_(store, all, now) {
  let count = 0;
  for (const k of Object.keys(all)) {
    if (!/^AUB_PAIR_[a-f0-9]{32}$/.test(k)) continue;
    const pair = JSON.parse(all[k]);
    if (Number.isSafeInteger(pair.until) && pair.until <= now) {
      store.deleteProperty(k);
      delete all[k];
    } else count++;
  }
  return count;
}
function sweep_() {
  const lock = LockService.getScriptLock();
  if (!lock.tryLock(3000)) return;
  try {
    const store = PropertiesService.getScriptProperties();
    clean_(store, store.getProperties(), Date.now());
  } finally {
    lock.releaseLock();
  }
}

function invite_(store, all, count, r, now) {
  const k = PREFIX_ + r.id;
  if (all[k]) return fail_('claimed');
  if (count >= LIMIT_) return fail_('full');
  const matches = /^https:\/\/script\.google\.com\/macros\/s\/([a-zA-Z0-9_-]{24,180})\/exec$/
    .exec(ScriptApp.getService().getUrl() || '');
  if (!matches) return fail_();
  const times = JSON.parse(all[ATTEMPTS_] || '[]').filter(t => t > now - DAY_);
  if (times.length >= LIMIT_ || MailApp.getRemainingDailyQuota() < 1) return fail_('quota');
  // A one-use permission to submit encrypted updates. No read secret here.
  const link = JOIN_ + [matches[1], r.id, r.claim, digest_(r.pub)].join('.');
  const intro = 'AI Usage Bar Sessions で AI の利用状況を共有するお誘いです。共有は任意です。';
  const steps = 'Windows 版 beta.12 以降を開き、リンク先で共有する項目と期間を確認してください。リンクを開くだけでは共有されません。';
  const warning = '送信者に心当たりがある場合だけ許可してください。転送先でも使えるリンクです。第三者に渡さないでください。';
  const title = '共有内容を確認する（48時間以内・1回限り）';
  times.push(now);
  store.setProperty(ATTEMPTS_, JSON.stringify(times));
  store.setProperty(k, JSON.stringify({state:'waiting', until:now + 2 * DAY_, pub:r.pub,
    read:pass_(r.id,r.read), claim:pass_(r.id,r.claim)}));
  try {
    MailApp.sendEmail({
      to:r.to, subject:'AI Usage Bar Sessions の共有への招待',
      body:[intro, steps, title + '\n' + link, warning].join('\n\n'),
      htmlBody:'<p>' + intro + '</p><p>' + steps + '</p><p><a href="' + link + '">' +
        title + '</a></p><p>' + warning + '</p>'
    });
  } catch (_) {
    store.deleteProperty(k);
    return fail_('mail');
  }
  return {ok:true};
}

function run_(r) {
  const lock = LockService.getScriptLock();
  if (!lock.tryLock(3000)) return fail_('busy');
  try {
    const store = PropertiesService.getScriptProperties();
    const all = store.getProperties();
    const now = Date.now();
    const count = clean_(store, all, now);
    if (!hex_(all[ADMIN_])) return fail_();
    if (r.op === 'ping' || r.op === 'invite') {
      if (!same_(all[ADMIN_], r.admin)) return fail_();
      const owner = Session.getEffectiveUser().getEmail();
      if (!owner) return fail_();
      return r.op === 'ping' ? {ok:true,owner:owner} : invite_(store, all, count, r, now);
    }
    const k = PREFIX_ + r.id;
    if (!all[k]) return fail_('expired');
    const a = JSON.parse(all[k]);
    if (r.op === 'get' || r.op === 'remove') {
      if (!same_(a.read, pass_(r.id,r.read))) return fail_();
      if (r.op === 'get') return {ok:true,state:a.state,until:String(a.until),blob:a.state === 'active' ? a.blob : ''};
      store.deleteProperty(k);
      return {ok:true};
    }
    if (r.op === 'accept' || r.op === 'preview') {
      if (a.state !== 'waiting') {
        // A retry after a lost acknowledgement cannot extend or alter the grant.
        if (a.state === 'active' && r.op === 'accept' && same_(a.write, pass_(r.id,r.write))) return {ok:true};
        return fail_('claimed');
      }
      if (!same_(a.claim, pass_(r.id,r.claim))) return fail_();
      if (r.op === 'preview') return {ok:true,owner:Session.getEffectiveUser().getEmail(),pub:a.pub};
      const write = pass_(r.id,r.write);
      if (same_(write,a.read) || same_(r.write,all[ADMIN_])) return fail_();
      store.setProperty(k, JSON.stringify({state:'active',until:now + r.days * DAY_,
        read:a.read,write:write,blob:r.blob,start:now,changes:0}));
      return {ok:true};
    }
    if (!same_(a.write,pass_(r.id,r.write))) return fail_();
    if (r.op === 'stop') {
      if (a.state !== 'stopped') {
        store.setProperty(k, JSON.stringify({state:'stopped',read:a.read,write:a.write,until:now + DAY_}));
      }
      return {ok:true};
    }
    if (r.op !== 'put' || a.state !== 'active') return fail_('expired');
    if (r.blob === a.blob) return {ok:true};
    if (now >= a.start + HOUR_) { a.start = now; a.changes = 0; }
    if (a.changes >= 60) return fail_('quota');
    a.changes++;
    a.blob = r.blob;
    store.setProperty(k, JSON.stringify(a));
    return {ok:true};
  } finally {
    lock.releaseLock();
  }
}

function doPost(event) {
  let response;
  try {
    const r = parse_(event);
    response = r ? run_(r) : fail_();
  } catch (_) {
    response = fail_();
  }
  return ContentService.createTextOutput(JSON.stringify(response)).setMimeType(ContentService.MimeType.JSON);
}
function doGet() {
  return HtmlService.createHtmlOutput('<!doctype html><html lang="ja"><head><meta charset="utf-8">' +
    '<title>AI Usage Bar Sessions</title></head><body><h1>AI Usage Bar Sessions</h1>' +
    '<p>暗号化した利用状況の受け取り先です。このページでは共有を開始できません。</p>' +
    '<p>送信者を確認し、招待メールのリンクから Windows アプリを開いてください。</p></body></html>');
}
