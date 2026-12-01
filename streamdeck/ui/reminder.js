'use strict';
// Settings panel of the リマインダー key (Property Inspector): the command of the user's script and its work folder.
// They are saved as the plugin's global settings, which stay on this PC: a key's own settings travel with exported
// profiles, and a command must never come in that way. Every リマインダー key uses the same command.
// The plugin checks both again before it runs anything.
const WORKDIR = /^([a-z]:[\\/]|\\\\[^\\]+\\)/i;
const MAX_COMMAND = 1024;
const NOTES = {
  command: 'まだのことを1行に1つ出す命令です。全部のリマインダーのキーで共通です。例: python -X utf8 scripts\\remind.py',
  workdir: 'スクリプトを動かすフォルダーです。例: C:\\Notes',
};
const $ = id => document.getElementById(id);
// The global settings as last received (the tray app's location is kept there too); nothing is saved before they arrive.
let socket = null, uuid = '', globals = null;

function send(event, payload) {
  if (!socket || socket.readyState !== 1) return;
  socket.send(JSON.stringify(payload === undefined ? { event, context: uuid } : { event, context: uuid, payload }));
}
function showNote(id, text, error) {
  const note = $(id + 'Note');
  note.textContent = text; note.classList.toggle('error', error);
}
function showGlobals(value) {
  globals = value && typeof value === 'object' ? value : {};
  $('command').value = typeof globals.reminderCommand === 'string' ? globals.reminderCommand : '';
  $('workdir').value = typeof globals.reminderWorkdir === 'string' ? globals.reminderWorkdir : '';
  $('command').disabled = false; $('workdir').disabled = false;
}
function save() {
  if (globals === null) return;
  const command = $('command').value.trim(), workdir = $('workdir').value.trim();
  let wrong = false;
  if (command.length > MAX_COMMAND) { showNote('command', '命令は1024文字までです', true); wrong = true; } else showNote('command', NOTES.command, false);
  if (workdir && !WORKDIR.test(workdir)) { showNote('workdir', 'フルパスを入力してください', true); wrong = true; } else showNote('workdir', NOTES.workdir, false);
  if (wrong) return;
  globals = { ...globals, reminderCommand: command, reminderWorkdir: workdir };
  send('setGlobalSettings', globals);
}

$('command').disabled = true; $('workdir').disabled = true;
$('command').addEventListener('change', save);
$('workdir').addEventListener('change', save);

// Called by Stream Deck when the panel opens.
window.connectElgatoStreamDeckSocket = (port, propertyInspectorUUID, registerEvent) => {
  uuid = propertyInspectorUUID;
  socket = new WebSocket('ws://127.0.0.1:' + port);
  socket.onopen = () => { socket.send(JSON.stringify({ event: registerEvent, uuid })); send('getGlobalSettings'); };
  socket.onmessage = event => {
    let message;
    try { message = JSON.parse(event.data); } catch { return; }
    if (message.event === 'didReceiveGlobalSettings') showGlobals(message.payload && message.payload.settings);
  };
};
