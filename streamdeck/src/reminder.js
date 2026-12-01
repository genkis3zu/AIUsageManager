'use strict';
// The リマインダー key runs the user's own script and reads only what it prints, in the list format the app's
// まだのこと window reads too (src/Reminder.cs; both are tested against tests/data/reminder-list-sample.txt).
// The script is run the way the app runs it (src/NowDoingScript.cs): no shell, no window, no batch files, a time limit.

const REMINDER_TIMEOUT_MS = 3000, REMINDER_MAX_BYTES = 4096, REMINDER_MAX_LINES = 20, MAX_REASON = 100, MAX_COMMAND = 1024;
const TIME = /^([01][0-9]|2[0-3]):[0-5][0-9](?: |$)/;
// A mark is a short first word with no letters and no digits (an emoji or a symbol), shown on the key's top line.
const MARK = /^[^\p{L}\p{N}]+$/u;
const trimSpaces = value => value.replace(/^ +| +$/g, '');

function parseList(output) {
  const items = [];
  for (const raw of String(output || '').replace(/\r\n/g, '\n').replace(/\r/g, '\n').split('\n')) {
    const line = trimSpaces(raw.replace(/[\u0000-\u001f\u007f]/g, ' '));
    let time = null, text = line;
    if (TIME.test(line)) { time = line.slice(0, 5); text = trimSpaces(line.slice(5)); }
    if (!text) continue;
    let mark = null, body = text;
    const space = text.indexOf(' ');
    if (space > 0) {
      const word = text.slice(0, space), rest = trimSpaces(text.slice(space + 1));
      if (rest && word.length <= 8 && MARK.test(word)) { mark = word; body = rest; }
    }
    // The line handed back to the 済み script is the one printed, without the spaces and tabs around it.
    items.push({ line: raw.replace(/^[ \t]+|[ \t]+$/g, ''), time, text, mark, body });
  }
  return items;
}

// Spaces and tabs outside double quotes separate the words; the quotes are dropped and a backslash is an ordinary
// character. Null for an empty command or a quote that is not closed (NowDoingCommand.Split in the app).
function splitCommand(command) {
  if (typeof command !== 'string') return null;
  const words = [];
  let word = '', quoted = false, started = false;
  for (const c of command) {
    if (c === '"') { quoted = !quoted; started = true; continue; }
    if (!quoted && (c === ' ' || c === '\t')) { if (started) { words.push(word); word = ''; started = false; } continue; }
    word += c; started = true;
  }
  if (quoted) return null;
  if (started) words.push(word);
  return words.length ? words : null;
}

const validWorkdir = value => typeof value === 'string' && (/^[a-z]:[\\/]/i.test(value) || /^\\\\[^\\]+\\/.test(value));

function normalizeReminderSettings(raw) {
  const text = value => typeof value === 'string' ? value.trim() : '';
  const command = text(raw && raw.command), workdir = text(raw && raw.workdir);
  return { command: command.length > MAX_COMMAND ? '' : command, workdir };
}

// A byte order mark at the start is dropped, as the app's script runner does.
const decode = buffer => buffer.toString('utf8').replace(/^﻿/, '').replace(/\r\n/g, '\n').replace(/\r/g, '\n').replace(/\n+$/, '');
function firstError(buffer) {
  for (const raw of decode(buffer).split('\n')) {
    const line = raw.trim();
    if (!line) continue;
    if (line.length <= MAX_REASON) return line;
    const code = line.charCodeAt(MAX_REASON - 1);
    return line.slice(0, code >= 0xd800 && code <= 0xdbff ? MAX_REASON - 1 : MAX_REASON);
  }
  return null;
}
const failed = reason => ({ ok: false, reason });

// Never rejects: every problem comes back as { ok: false, reason }.
function runReminderScript(settings, { spawn, isDirectory, timers }) {
  const words = splitCommand(settings && settings.command);
  if (!words) return Promise.resolve(failed('命令の書き方が違います'));
  // Windows runs a batch file through cmd.exe, which reads the arguments again.
  if (/\.(bat|cmd)$/i.test(words[0])) return Promise.resolve(failed('バッチファイル（.bat・.cmd）は使えません'));
  const workdir = settings.workdir;
  let folder = false;
  try { folder = validWorkdir(workdir) && isDirectory(workdir) === true; } catch { folder = false; }
  if (!folder) return Promise.resolve(failed('作業フォルダーがありません'));
  const cannotStart = `起動できません（${words[0]}）`;
  return new Promise(resolve => {
    let done = false, child = null, timer = null, outBytes = 0, errBytes = 0;
    const out = [], err = [];
    const finish = result => { if (done) return; done = true; if (timer) timers.clearTimeout(timer); resolve(result); };
    const end = reason => { if (done) return; try { child.kill(); } catch { /* already gone */ } finish(failed(reason)); };
    try {
      child = spawn(words[0], words.slice(1), { shell: false, windowsHide: true, cwd: workdir, stdio: ['ignore', 'pipe', 'pipe'] });
    } catch { finish(failed(cannotStart)); return; }
    timer = timers.setTimeout(() => end(`時間切れ（${Math.ceil(REMINDER_TIMEOUT_MS / 1000)}秒）`), REMINDER_TIMEOUT_MS);
    child.once('error', () => end(cannotStart));
    child.stdout.on('data', chunk => {
      outBytes += chunk.length;
      if (outBytes > REMINDER_MAX_BYTES) { end('出力が多すぎます'); return; }
      out.push(chunk);
    });
    child.stderr.on('data', chunk => { if (errBytes < REMINDER_MAX_BYTES) { err.push(chunk); errBytes += chunk.length; } });
    child.once('close', code => {
      if (done) return;
      const text = decode(Buffer.concat(out));
      if (text.length > 0 && text.split('\n').length > REMINDER_MAX_LINES) { finish(failed('出力が多すぎます')); return; }
      if (code !== 0) { finish(failed(firstError(Buffer.concat(err)) || `終了コード ${code}`)); return; }
      finish({ ok: true, items: parseList(text) });
    });
  });
}

// The item whose time came after `fromMs` and by `toMs` on the PC's own clock; when several did, the latest one
// (the first in the list for the same time). A new day is counted from its 00:00.
function crossed(items, fromMs, toMs) {
  const to = new Date(toMs), dayStart = new Date(to.getFullYear(), to.getMonth(), to.getDate()).getTime();
  const from = fromMs < dayStart ? dayStart - 1 : fromMs;
  let best = null, bestAt = -Infinity;
  for (const item of items || []) {
    if (!item.time) continue;
    const at = new Date(to.getFullYear(), to.getMonth(), to.getDate(), Number(item.time.slice(0, 2)), Number(item.time.slice(3, 5))).getTime();
    if (at > from && at <= toMs && at > bestAt) { best = item; bestAt = at; }
  }
  return best;
}

// Which item of a new list to show: the one on show if it is still there, otherwise the same position (or the last).
function keepShown(oldItems, oldIndex, newItems) {
  if (!newItems || newItems.length === 0) return 0;
  const old = oldItems && oldItems[oldIndex];
  if (old) {
    const same = newItems.findIndex(item => item.line === old.line && item.time === old.time);
    if (same >= 0) return same;
  }
  return Math.min(Math.max(0, oldIndex), newItems.length - 1);
}

module.exports = {
  REMINDER_TIMEOUT_MS, REMINDER_MAX_BYTES, REMINDER_MAX_LINES,
  parseList, splitCommand, validWorkdir, normalizeReminderSettings, runReminderScript, crossed, keepShown,
};
