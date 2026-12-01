'use strict';
// Settings panel of the リマインダー key (Property Inspector): the command of the user's script and its work folder.
// The plugin checks both again before it runs anything.
const WORKDIR = /^([a-z]:[\\/]|\\\\[^\\]+\\)/i;
const MAX_COMMAND = 1024;
const NOTES = {
  command: 'まだのことを1行に1つ出す命令です。例: python -X utf8 scripts\\remind.py',
  workdir: 'スクリプトを動かすフォルダーです。例: C:\\Notes',
};
const $ = id => document.getElementById(id);
let socket = null, uuid = '', settings = {};

function send(event, payload) {
  if (!socket || socket.readyState !== 1) return;
  socket.send(JSON.stringify(payload === undefined ? { event, context: uuid } : { event, context: uuid, payload }));
}
function showNote(id, text, error) {
  const note = $(id + 'Note');
  note.textContent = text; note.classList.toggle('error', error);
}
function showSettings(value) {
  settings = value || {};
  $('command').value = typeof settings.command === 'string' ? settings.command : '';
  $('workdir').value = typeof settings.workdir === 'string' ? settings.workdir : '';
}
function save() {
  const command = $('command').value.trim(), workdir = $('workdir').value.trim();
  let wrong = false;
  if (command.length > MAX_COMMAND) { showNote('command', '命令は1024文字までです', true); wrong = true; } else showNote('command', NOTES.command, false);
  if (workdir && !WORKDIR.test(workdir)) { showNote('workdir', 'フルパスを入力してください', true); wrong = true; } else showNote('workdir', NOTES.workdir, false);
  if (wrong) return;
  settings = { ...settings, command, workdir };
  send('setSettings', settings);
}

$('command').addEventListener('change', save);
$('workdir').addEventListener('change', save);

// Called by Stream Deck when the panel opens.
window.connectElgatoStreamDeckSocket = (port, propertyInspectorUUID, registerEvent, info, actionInfo) => {
  uuid = propertyInspectorUUID;
  try { showSettings(JSON.parse(actionInfo).payload.settings); } catch { showSettings({}); }
  socket = new WebSocket('ws://127.0.0.1:' + port);
  socket.onopen = () => { socket.send(JSON.stringify({ event: registerEvent, uuid })); };
  socket.onmessage = event => {
    let message;
    try { message = JSON.parse(event.data); } catch { return; }
    if (message.event === 'didReceiveSettings') showSettings(message.payload && message.payload.settings);
  };
};
