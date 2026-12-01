const { test } = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs'), path = require('node:path');
const { EventEmitter } = require('node:events');
const { parseList, splitCommand, validWorkdir, normalizeReminderSettings, runReminderScript, crossed, keepShown } = require('../src/reminder');

const NOTES = 'C:\\Notes';
const SETTINGS = { command: 'python -X utf8 "C:\\My Notes\\r.py"', workdir: NOTES };

// A child process that does what `behave` says once the run has started listening to it.
function fakeSpawn(behave, { throws = false } = {}) {
  const calls = [], children = [];
  const spawn = (file, args, options) => {
    calls.push({ file, args, options });
    if (throws) throw new Error('spawn EINVAL');
    const child = new EventEmitter();
    child.stdout = new EventEmitter(); child.stderr = new EventEmitter(); child.killed = false;
    child.kill = () => { child.killed = true; return true; };
    children.push(child);
    setImmediate(() => behave(child));
    return child;
  };
  return { spawn, calls, children };
}
function fakeTimers() {
  const list = [];
  return { list, setTimeout(fn, ms) { const t = { fn, ms, cleared: false }; list.push(t); return t; }, clearTimeout(t) { if (t) t.cleared = true; } };
}
const run = (settings, behave, options = {}) => {
  const fake = fakeSpawn(behave, options), timers = options.timers || fakeTimers();
  const result = runReminderScript(settings, { spawn: fake.spawn, isDirectory: p => p === NOTES, timers });
  return { result, fake, timers };
};
const exit = (code, out = '', err = '') => child => {
  if (out) child.stdout.emit('data', Buffer.from(out, 'utf8'));
  if (err) child.stderr.emit('data', Buffer.from(err, 'utf8'));
  child.emit('close', code);
};

test('the shared sample parses to the expected items', () => {
  const root = path.resolve(__dirname, '..', '..');
  const sample = fs.readFileSync(path.join(root, 'tests', 'data', 'reminder-list-sample.txt'), 'utf8');
  const expected = JSON.parse(fs.readFileSync(path.join(root, 'tests', 'data', 'reminder-list-expected.json'), 'utf8'));
  assert.deepEqual(parseList(sample), expected);
});
test('commands split like the app', () => {
  assert.deepEqual(splitCommand('python -X utf8 "C:\\My Notes\\after.py"'), ['python', '-X', 'utf8', 'C:\\My Notes\\after.py']);
  assert.deepEqual(splitCommand('C:\\x\\a.exe'), ['C:\\x\\a.exe']);
  assert.deepEqual(splitCommand('\t"C:\\Program Files\\py.exe"\t-3  x '), ['C:\\Program Files\\py.exe', '-3', 'x']);
  for (const bad of ['  ', '', null, '"a b']) assert.equal(splitCommand(bad), null);
});
test('work folders are full paths and settings are cleaned', () => {
  assert.ok(validWorkdir('C:\\Notes') && validWorkdir('d:/notes') && validWorkdir('\\\\server\\share'));
  for (const bad of ['notes', '\\notes', 'C:notes', '', null, '\\\\server']) assert.equal(validWorkdir(bad), false, String(bad));
  assert.deepEqual(normalizeReminderSettings({ command: '  python r.py ', workdir: ' C:\\Notes ' }), { command: 'python r.py', workdir: 'C:\\Notes' });
  assert.deepEqual(normalizeReminderSettings({ command: 'x'.repeat(1025), workdir: 3 }), { command: '', workdir: '' });
  assert.deepEqual(normalizeReminderSettings(null), { command: '', workdir: '' });
});
test('runs without a shell, hidden, in the work folder, with nothing added', async () => {
  const { result, fake } = run(SETTINGS, exit(0, 'a\n'));
  assert.deepEqual(await result, { ok: true, items: parseList('a') });
  assert.equal(fake.calls.length, 1);
  assert.equal(fake.calls[0].file, 'python');
  assert.deepEqual(fake.calls[0].args, ['-X', 'utf8', 'C:\\My Notes\\r.py']);
  assert.deepEqual(fake.calls[0].options, { shell: false, windowsHide: true, cwd: NOTES, stdio: ['ignore', 'pipe', 'pipe'] });
});
test('.bat and .cmd are refused before anything starts', async () => {
  for (const command of ['C:\\x\\run.bat', 'run.CMD a', '"C:\\a b\\x.BAT"']) {
    const { result, fake } = run({ command, workdir: NOTES }, exit(0));
    assert.deepEqual(await result, { ok: false, reason: 'バッチファイル（.bat・.cmd）は使えません' });
    assert.equal(fake.calls.length, 0);
  }
});
test('a missing or relative work folder is refused', async () => {
  for (const workdir of ['notes', 'C:\\None', '']) {
    const { result, fake } = run({ command: 'python r.py', workdir }, exit(0));
    assert.deepEqual(await result, { ok: false, reason: '作業フォルダーがありません' });
    assert.equal(fake.calls.length, 0);
  }
});
test('an open quote is refused', async () => {
  const { result, fake } = run({ command: 'python "r.py', workdir: NOTES }, exit(0));
  assert.deepEqual(await result, { ok: false, reason: '命令の書き方が違います' });
  assert.equal(fake.calls.length, 0);
});
test('a program that cannot start', async () => {
  const missing = run({ command: 'python r.py', workdir: NOTES }, child => { child.emit('error', Object.assign(new Error('spawn python ENOENT'), { code: 'ENOENT' })); child.emit('close', -4058); });
  assert.deepEqual(await missing.result, { ok: false, reason: '起動できません（python）' });
  const thrown = run({ command: 'python r.py', workdir: NOTES }, exit(0), { throws: true });
  assert.deepEqual(await thrown.result, { ok: false, reason: '起動できません（python）' });
});
test('a script still running after 3 seconds is ended', async () => {
  const { result, fake, timers } = run(SETTINGS, () => {});
  await new Promise(r => setImmediate(r));
  const timeout = timers.list.find(t => t.ms === 3000);
  assert.ok(timeout);
  timeout.fn();
  assert.deepEqual(await result, { ok: false, reason: '時間切れ（3秒）' });
  assert.equal(fake.children[0].killed, true);
});
test('a script that ends in time clears its timer', async () => {
  const { result, timers } = run(SETTINGS, exit(0, 'a'));
  await result;
  assert.equal(timers.list.length, 1); assert.equal(timers.list[0].cleared, true);
});
test('more than 4096 bytes or 20 lines fails and the output is not used', async () => {
  const big = run(SETTINGS, child => { child.stdout.emit('data', Buffer.alloc(4097, 0x61)); child.emit('close', 0); });
  assert.deepEqual(await big.result, { ok: false, reason: '出力が多すぎます' });
  assert.equal(big.fake.children[0].killed, true);
  const many = run(SETTINGS, exit(0, 'l\n'.repeat(21)));
  assert.deepEqual(await many.result, { ok: false, reason: '出力が多すぎます' });
  const twenty = run(SETTINGS, exit(0, 'l\n'.repeat(20)));
  assert.equal((await twenty.result).items.length, 20);
  const exact = run(SETTINGS, exit(0, 'x'.repeat(4096)));
  assert.equal((await exact.result).ok, true);
});
test('a failed exit gives the first error line, at most 100 characters, or the exit code', async () => {
  const reason = run(SETTINGS, exit(1, '', '\r\n  今日の日誌がまだありません\r\n2行目'));
  assert.deepEqual(await reason.result, { ok: false, reason: '今日の日誌がまだありません' });
  const silent = run(SETTINGS, exit(1));
  assert.deepEqual(await silent.result, { ok: false, reason: '終了コード 1' });
  const long = run(SETTINGS, exit(2, '', 'あ'.repeat(101)));
  assert.deepEqual(await long.result, { ok: false, reason: 'あ'.repeat(100) });
  const emoji = run(SETTINGS, exit(2, '', 'a'.repeat(99) + '🎯'));
  assert.deepEqual(await emoji.result, { ok: false, reason: 'a'.repeat(99) });
});
test('exit 0 gives the items, and empty output gives none', async () => {
  const two = run(SETTINGS, exit(0, '08:00 🎯 a\r\nb\r\n'));
  const value = await two.result;
  assert.equal(value.ok, true); assert.deepEqual(value.items.map(i => i.text), ['🎯 a', 'b']);
  const none = run(SETTINGS, exit(0, ''));
  assert.deepEqual(await none.result, { ok: true, items: [] });
});
test('crossed picks the latest time passed between two moments on the local clock', () => {
  const items = parseList('07:30 a\n08:00 b\n08:00 c\nd\n21:00 e\n00:00 f');
  const at = (h, m, s = 0, day = 1) => new Date(2026, 11, day, h, m, s).getTime();
  assert.equal(crossed(items, at(7, 29, 50), at(7, 30, 5)).text, 'a');
  assert.equal(crossed(items, at(7, 0), at(8, 10)).text, 'b');
  assert.equal(crossed(items, at(8, 0, 0), at(8, 0, 10)), null);
  assert.equal(crossed(items, at(23, 59, 0), at(0, 0, 30, 2)).text, 'f');
  assert.equal(crossed(items, at(9, 0), at(9, 0)), null);
  assert.equal(crossed([], at(7, 0), at(9, 0)), null);
});
test('keepShown keeps the same line, else the same position, else the last', () => {
  const a = parseList('x\ny\nz'), b = parseList('w\ny\nz'), c = parseList('p');
  assert.equal(keepShown(a, 1, b), 1); assert.equal(keepShown(a, 0, b), 0); assert.equal(keepShown(a, 2, c), 0);
  assert.equal(keepShown(a, 1, parseList('y\nq')), 0); assert.equal(keepShown(a, 0, []), 0);
  assert.equal(keepShown(null, 3, b), 2);
});
test('a byte order mark at the start of the output is dropped, as the app does', async () => {
  const { result } = run(SETTINGS, exit(0, '\ufeff08:00 a\nb'));
  const value = await result;
  assert.equal(value.items[0].time, '08:00'); assert.equal(value.items[0].text, 'a');
});
