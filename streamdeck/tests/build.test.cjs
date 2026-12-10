const { test } = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs'), path = require('node:path');
const { execFileSync } = require('node:child_process');
const { ACTIONS, STATUS_ACTION, WAITING_ACTION, NOW_DOING_ACTION, REMINDER_ACTION, PALETTES, GROUPS } = require('../src/settings');

const root = path.resolve(__dirname, '..', '..');
const out = path.join(root, 'build', 'streamdeck', 'io.github.genkis3zu.aiusagemanager.sdPlugin');
const FILES = ['manifest.json', 'bin/plugin.cjs', 'ui/settings.html', 'ui/settings.js', 'ui/reminder.html', 'ui/reminder.js', 'imgs/plugin.svg', 'imgs/category.svg', 'imgs/action.svg', 'imgs/key.svg', 'LICENSE'];
const listFiles = dir => fs.readdirSync(dir, { withFileTypes: true }).flatMap(e => e.isDirectory() ? listFiles(path.join(dir, e.name)).map(f => e.name + '/' + f) : [e.name]);

test('build writes exactly the plugin files', () => {
  fs.mkdirSync(out, { recursive: true }); fs.writeFileSync(path.join(out, 'stale.txt'), 'old');
  execFileSync(process.execPath, [path.join(root, 'tools', 'build-streamdeck.cjs')], { cwd: root, stdio: 'pipe' });
  assert.deepEqual(listFiles(out).sort(), [...FILES].sort());
});
test('manifest has the plugin identity, Node 24, four usage keys, the AIの状況, 対応待ち, いまやってること and リマインダー keys', () => {
  const m = JSON.parse(fs.readFileSync(path.join(out, 'manifest.json'), 'utf8'));
  assert.equal(m.UUID, 'io.github.genkis3zu.aiusagemanager'); assert.equal(m.Name, 'AI Usage Manager'); assert.equal(m.Version, '1.8.0.0');
  assert.equal(m.CodePath, 'bin/plugin.cjs'); assert.deepEqual(m.Nodejs, { Version: '24' }); assert.equal(m.SDKVersion, 2);
  assert.equal(m.Software.MinimumVersion, '7.6'); assert.deepEqual(m.OS, [{ Platform: 'windows', MinimumVersion: '10' }]);
  assert.equal(m.Icon, 'imgs/plugin'); assert.equal(m.CategoryIcon, 'imgs/category'); assert.equal(m.Category, 'AI Usage Manager');
  assert.deepEqual(m.Actions.map(a => [a.UUID, a.Name]), [...Object.entries(ACTIONS).map(([uuid, name]) => [uuid, name + ' 使用量']), [STATUS_ACTION, 'AIの状況'], [WAITING_ACTION, '対応待ち'], [NOW_DOING_ACTION, 'いまやってること'], [REMINDER_ACTION, 'リマインダー']]);
  assert.equal(m.Actions.at(-2).UUID, 'io.github.genkis3zu.aiusagemanager.nowdoing');
  assert.equal(m.Actions.at(-2).Tooltip, '押すと小さな窓を開き、入れた1行を今日の日誌の日中ログに書きます');
  assert.equal(m.Actions.at(-1).UUID, 'io.github.genkis3zu.aiusagemanager.reminder');
  assert.equal(m.Actions.at(-1).Tooltip, '今日の日誌のまだのことを1つずつ出します。押すと次へ、長押しで「まだのこと」の窓と日誌を開きます');
  for (const a of m.Actions) {
    // The AIの状況, 対応待ち and いまやってること keys have nothing to set, so they have no settings panel.
    // The リマインダー key has a panel of its own for its command and work folder.
    assert.equal(a.PropertyInspectorPath, a.UUID === REMINDER_ACTION ? 'ui/reminder.html' : [STATUS_ACTION, WAITING_ACTION, NOW_DOING_ACTION].includes(a.UUID) ? undefined : 'ui/settings.html', a.UUID);
    assert.deepEqual(a.Controllers, ['Keypad']); assert.equal(a.Icon, 'imgs/action');
    assert.equal(a.SupportedInMultiActions, false); assert.equal(a.UserTitleEnabled, false); assert.deepEqual(a.States, [{ Image: 'imgs/key', ShowTitle: false }]);
  }
});
test('the bundle loads without connecting and exports the plugin', () => {
  const bundle = require(path.join(out, 'bin', 'plugin.cjs'));
  assert.equal(typeof bundle.createPlugin, 'function'); assert.equal(typeof bundle.main, 'function');
});
test('the bundle has no network or credential access', () => {
  const raw = fs.readFileSync(path.join(out, 'bin', 'plugin.cjs'), 'utf8');
  // The two status pages are only handed to Stream Deck to open in the browser; the plugin never requests them.
  assert.ok(raw.includes("'https://status.claude.com/'") && raw.includes("'https://status.openai.com/'"));
  const text = raw.replaceAll('http://www.w3.org/2000/svg', '').replaceAll("'https://status.claude.com/'", '').replaceAll("'https://status.openai.com/'", '');
  for (const banned of ['http://', 'https://', 'wss://', 'node:http', 'node:https', 'node:tls', 'node:dns', 'node:dgram', 'fetch(', 'XMLHttpRequest', '.credentials.json', 'auth.json'])
    assert.ok(!text.includes(banned), banned);
  // The only WebSocket address is Stream Deck's own on this PC.
  const sockets = [...text.matchAll(/ws:\/\/[^'"`\s]*/g)].map(m => m[0]);
  assert.ok(sockets.length > 0 && sockets.every(s => s.startsWith('ws://127.0.0.1:')), sockets.join(' '));
  // node:net is used only for the named pipe (connect with a path, never host/port).
  assert.ok(!/host\s*:/.test(text) && !/\.connect\(\s*\d/.test(text));
});
test('the settings panel offers the Antigravity groups, on that key only', () => {
  const html = fs.readFileSync(path.join(out, 'ui', 'settings.html'), 'utf8'), js = fs.readFileSync(path.join(out, 'ui', 'settings.js'), 'utf8');
  for (const group of GROUPS) assert.ok(html.includes(`<option value="${group}">${group}</option>`), group);
  assert.match(html, /<div class="row" id="groupRow" hidden>/); assert.ok(html.includes('[hidden] { display: none; }'));
  assert.ok(js.includes(".endsWith('.antigravity')"));
});
test('the settings panel offers every palette and loads nothing external', () => {
  const html = fs.readFileSync(path.join(out, 'ui', 'settings.html'), 'utf8'), js = fs.readFileSync(path.join(out, 'ui', 'settings.js'), 'utf8');
  for (const p of PALETTES) { assert.ok(js.includes(`'${p.id}'`), p.id); assert.ok(js.includes(`'${p.label}'`), p.label); }
  assert.doesNotMatch(html + js, /https?:\/\//);
});
test('the reminder settings panel loads nothing external and checks the work folder and the command length', () => {
  const html = fs.readFileSync(path.join(out, 'ui', 'reminder.html'), 'utf8'), js = fs.readFileSync(path.join(out, 'ui', 'reminder.js'), 'utf8');
  assert.doesNotMatch(html + js, /https?:\/\//);
  assert.ok(html.includes('id="command"') && html.includes('id="workdir"') && html.includes('src="reminder.js"'));
  assert.ok(js.includes('フルパスを入力してください') && js.includes('命令は1024文字までです'));
  // The command and folder are plugin-wide settings, kept on this PC: never the key's own settings, which travel with
  // exported profiles. Both panels add to the global settings instead of replacing what the other one saved.
  assert.ok(js.includes("'getGlobalSettings'") && js.includes("'setGlobalSettings'") && !js.includes("'setSettings'"));
  assert.ok(js.includes('reminderCommand') && js.includes('reminderWorkdir') && js.includes('...globals'));
  // Saved while typing too: a panel closed with the cursor still in a field must not lose what was typed there.
  assert.ok(js.includes("addEventListener('input'"));
  const usage = fs.readFileSync(path.join(out, 'ui', 'settings.js'), 'utf8');
  assert.ok(usage.includes("send('setGlobalSettings', { ...globals, appPath: value })"));
});
