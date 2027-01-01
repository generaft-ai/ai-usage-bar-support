// Run with node tests/duet-card.test.cjs. No browser, network or account is used.
'use strict';
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');

// Resolve the actual C# string literals and references that compose Script.
// Fail on unsupported syntax instead of testing a second copy of the reader.
function embeddedScript(file = 'DuetCard', field = 'Script') {
  const src = fs.readFileSync(path.join(__dirname, '../src', file + '.cs'), 'utf8');
  const strings = new Map();
  const term = /\s*(?:@"((?:""|[^"])*)"|("(?:\\.|[^"\\])*")|(\w+))\s*([+;])/y;
  for (const def of src.matchAll(/\b(?:const|static readonly)\s+string\s+(\w+)\s*=/g)) {
    term.lastIndex = def.index + def[0].length;
    let value = '';
    for (;;) {
      const part = term.exec(src);
      assert.ok(part, 'Unsupported string expression in ' + def[1]);
      if (part[1] !== undefined) value += part[1].replace(/""/g, '"');
      else if (part[2]) value += JSON.parse(part[2]);
      else { assert.ok(strings.has(part[3]), part[3]); value += strings.get(part[3]); }
      if (part[4] === ';') break;
    }
    if (def[1] === field) return new vm.Script(value, { filename: file + '.' + field });
    strings.set(def[1], value);
  }
  assert.fail('Missing ' + file + '.' + field);
}
const script = embeddedScript();

// Only the rendered text, siblings, attributes and selectors used by this reader.
class Element {
  constructor(tag, attrs, ...nodes) {
    this.tag = tag;
    this.attrs = attrs;
    this.childNodes = nodes.map(n => typeof n === 'string' ? { nodeType: 3, nodeValue: n } : n);
    for (const child of this.childNodes) child.parentElement = this;
  }
  get children() { return this.childNodes.filter(c => c instanceof Element); }
  get firstElementChild() { return this.children[0] || null; }
  get nextElementSibling() {
    const nodes = this.parentElement.children;
    return nodes[nodes.indexOf(this) + 1] || null;
  }
  get innerText() {
    return this.childNodes.map(c => c.nodeType === 3 ? c.nodeValue : c.innerText).join(this.tag === 'span' ? '' : '\n');
  }
  getAttribute(k) { return this.attrs[k] ?? null; }
  hasAttribute(k) { return this.getAttribute(k) !== null; }
  matches(sel) {
    return sel.split(',').some(s => {
      const m = /^(\w*)\[([\w-]+)(?:=([\w-]+))?\]$/.exec(s);
      return m ? (!m[1] || this.tag === m[1]) && this.hasAttribute(m[2]) &&
        (!m[3] || this.getAttribute(m[2]) === m[3]) : s === this.tag;
    });
  }
  querySelectorAll(s) {
    return this.children.flatMap(c => [...(c.matches(s) ? [c] : []), ...c.querySelectorAll(s)]);
  }
  querySelector(s) { return this.querySelectorAll(s)[0] || null; }
  closest(s) { return this.matches(s) ? this : this.parentElement?.closest(s); }
  getClientRects() { return [{}]; }
  checkVisibility() { return true; }
}
const span = (...xs) => new Element('span', {}, ...xs);
const div = (...xs) => new Element('div', {}, ...xs);
const meter = n => new Element('div', { role: 'progressbar', 'aria-valuenow': String(n) });
const url = 'https://claude.ai/settings/usage';
const title = 'Claude Duet クレジット', icon = '\uF003', day = '24 時間の上限';
const week = ['6:15(木曜日)にリセット', '$12.25 / $125 USD 使用済み'];
const both = { duet: [...week, '13:20(月)にリセット', '$0 / $18 USD 使用済み'] };
function fixture({ layout = 'pair', glyph = icon, named = true, reset = '6:15 (木曜日)にリセット',
                   used = '12.25', percent = 9.8, daily = both.duet[3], caption = day, clock = '13:20 (月)にリセット' } = {}) {
  const weekly = [span('Claude ', span('Duet'), ' クレジット'), div(glyph), reset, meter(percent),
    span('$', span(used), ' / $', span('125'), '\u00a0USD 使用済み')];
  const extra = [day, clock, meter(0), daily];
  const group = new Element('section', { role: 'group', 'aria-label': named ? title : null },
    ...weekly, ...(layout === 'pair' ? extra : []));
  if (layout === 'pair' || layout === 'week') return group;
  const limit = new Element('section', { role: 'group', 'aria-label': caption }, ...extra);
  return layout === 'siblings' ? div(group, limit) : div(group, 'Other credits', limit);
}
let count = 0;
function check(description, nodes, expected, href = url, frame = false, reader = script) {
  const body = new Element('body', {}, div('Unrelated usage $9 / $99 USD used'), ...nodes);
  const document = { body, querySelector: s => body.querySelector(s), querySelectorAll: s => body.querySelectorAll(s) };
  const window = {};
  window.top = frame ? {} : window;
  const result = reader.runInNewContext({ document, window, location: { href } }, { timeout: 500 });
  assert.deepEqual(JSON.parse(JSON.stringify(result)), expected, description);
  count++;
}
assert.ok(fixture().innerText.startsWith(title + '\n' + icon + '\n6:15'));
for (const named of [true, false]) {
  check('icon on its own line', [fixture({ named })], both);
  check('no icon', [fixture({ named, glyph: '' })], both);
  check('weekly only', [fixture({ named, layout: 'week' })], { weeklyDuet: week });
  check('adjacent rows and empty query', [fixture({ named, layout: 'siblings' })], both, url + '?');
}
const english = ['ResetsThu6:15AM', '$12.25 of $125 USD used', 'ResetsMon1:20PM', '$0 / $18 USD used'];
check('English', [new Element('section', {}, span('Claude Duet credits'), 'Resets Thu 6:15 AM',
  english[1], '24-hour limit', 'Resets Mon 1:20 PM', english[3])], { duet: english });
for (const bad of [{ glyph: '\uF004' }, { glyph: icon + icon }, { used: '12' + icon + '.25' },
  { reset: '6:15' + icon + '(木)にリセット' }, { percent: 30 }, { daily: '' }, { daily: '$0 / $18 CAD used' },
  { daily: '$0 / $18 USD remaining' }, { layout: 'siblings', daily: '' }, { layout: 'separated' },
  { layout: 'siblings', caption: 'Unrelated balance' }]) check(JSON.stringify(bad), [fixture(bad)], null);
check('duplicate', [fixture(), fixture()], null);
check('hidden', [new Element('div', { hidden: '' }, fixture())], null);
check('loading', [new Element('div', { 'aria-busy': 'true' }, fixture())], null);
check('login', [fixture(), new Element('input', { type: 'password' })], null);
check('frame', [fixture()], null, url, true);
for (const bad of [url + '??', url + '?v=1', url + '?#', url + '/?', url + '#other',
  'https://claude.ai/login', 'https://claude.ai.example.org/settings/usage', 'http://claude.ai/settings/usage'])
  check(bad, [fixture()], null, bad);
const clock = '8:07にリセットされます';
for (const layout of ['pair', 'siblings']) {
  check('daily clock', [fixture({ layout, clock })], { duet: [...week, clock, both.duet[3]] });
  check('no undated week', [fixture({ layout, reset: clock })], null);
}
const badge = embeddedScript('ClaudeGrokPlans', 'UsageBadge');
const h = (s = 'ご利用状況') => new Element('h2', {}, s);
const heading = () => div(h(), span('Ultra'));
check('solo badge', [heading()], 'Ultra', url, false, badge);
check('different plan and upgrade', [div(h('Usage'), span('Pro')), new Element('button', {}, 'Ultra')], 'Pro', url, false, badge);
for (const nodes of [[heading(), heading()], [div(h(), span('Max'), span('Ultra'))],
    [div(h(), span('Upgrade to Ultra'))], [new Element('aside', {}, heading())],
    [div(h(), new Element('button', {}, 'Ultra'))], [new Element('div', { hidden: '' }, heading())],
    [div(h(), span('Unrecognized'))], [heading(), new Element('input', { type: 'password' })]])
  check('no unrelated or ambiguous badge', nodes, null, url, false, badge);
check('reject other origin', [heading()], null, 'https://example.invalid/settings/usage', false, badge);
check('reject subframe', [heading()], null, url, true, badge);
console.log('Duet and Claude plan readers passed ' + count + ' offline DOM checks.');
