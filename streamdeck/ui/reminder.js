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
// `typing`: saved while the text is being typed. A value that is not right yet is then not saved and not marked as wrong
// (the mark comes when the field is left); a right one is saved, so closing the panel with the cursor still in a field
// keeps what was typed.
function save(typing) {
  if (globals === null) return;
  const command = $('command').value.trim(), workdir = $('workdir').value.trim();
  const badCommand = command.length > MAX_COMMAND, badWorkdir = workdir !== '' && !WORKDIR.test(workdir);
  if (!typing || !badCommand) showNote('command', badCommand ? '命令は1024文字までです' : NOTES.command, badCommand);
  if (!typing || !badWorkdir) showNote('workdir', badWorkdir ? 'フルパスを入力してください' : NOTES.workdir, badWorkdir);
  if (badCommand || badWorkdir) return;
  if (globals.reminderCommand === command && globals.reminderWorkdir === workdir) return;
  globals = { ...globals, reminderCommand: command, reminderWorkdir: workdir };
  send('setGlobalSettings', globals);
}
let typingTimer = null;
function saveSoon() { clearTimeout(typingTimer); typingTimer = setTimeout(() => save(true), 400); }

$('command').disabled = true; $('workdir').disabled = true;
for (const id of ['command', 'workdir']) {
  $(id).addEventListener('input', saveSoon);
  $(id).addEventListener('change', () => { clearTimeout(typingTimer); save(false); });
}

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
