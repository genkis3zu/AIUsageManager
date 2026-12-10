'use strict';
const childProcess = require('node:child_process');
const fs = require('node:fs');
const { userSid, pipeName, readSnapshot } = require('./pipe');
const { initialConnection, nextConnection } = require('./state');
const { ACTIONS, STATUS_ACTION, WAITING_ACTION, NOW_DOING_ACTION, REMINDER_ACTION, APP_LINKS, normalizeKeySettings, nextStyle, nextPalette } = require('./settings');
const { heading, keyView, statusView, waitingView, nowDoingView, reminderView, renderKey, STATUS_TITLE, WAITING_TITLE } = require('./render');
const { STATUS_PAGES } = require('../../obsidian/src/usage');
const location = require('./location');
const { normalizeReminderSettings, runReminderScript, crossed, keepShown } = require('./reminder');
const { parseArgs, StreamDeck } = require('./streamdeck');

// After a launch the tray app needs a moment to open its pipe and publish its first values.
const POLL_MS = 5000, LONG_PRESS_MS = 500, RELAUNCH_POLLS_MS = [2000, 5000, 10000], NOTICE_MS = 5000;
// The リマインダー key runs its script every minute and looks at the clock every 15 s (without running the script).
const REMINDER_RUN_MS = 60000, REMINDER_CLOCK_MS = 15000;
// The settings panel saves while typing; a changed command runs only after it has stayed the same this long, so a
// half-typed command never runs.
const REMINDER_SETTLE_MS = 3000;
// The tray app is started by the plugin only right after Stream Deck starts (usually at sign-in).
const START_WINDOW_MS = 60000;
const SETTING_KEYS = ['style', 'metric', 'showReset', 'palette', 'group'];
const STATUS_SETTINGS = { palette: 'green' };

// Shows the tray app's shared values on the keys. It never queries an AI service itself.
function createPlugin({ deck, pipe, readSnapshot: read, resolveAppPath, launchApp, runReminder = async () => ({ ok: true, items: [] }), now = Date.now, timers }) {
  const keys = new Map();
  // Each リマインダー key's list, position, warning and clock, kept while the plugin runs, so a key that comes back
  // (another page or folder, the device connected again after sleep) continues where it stopped.
  const reminders = new Map();
  let reminderSettings = normalizeReminderSettings(null), reminderChangedAt = -Infinity;
  let connection = initialConnection(), interval = null, pending = null, manualPath = '', starting = false, startChecked = false, startRun = 0;
  let settingsReceived = false, startWanted = false;
  const startedAt = now();
  const message = (key, text) => ({ ...(key.service ? heading(key.service, key.settings) : { title: key.title }), kind: 'message', message: text, caption: '', tone: 'muted', bars: [] });
  const background = promise => { promise.catch(() => {}); };

  function render(context) {
    const key = keys.get(context);
    if (!key) return;
    // The いまやってること and リマインダー keys do not depend on the tray app, so they show nothing of its start.
    const view = key.notice ? message(key, key.notice) : key.nowDoing ? nowDoingView(connection, now()) : key.reminder ? reminderView(reminderState(context)) :
      starting ? message(key, '起動中') :
      key.status ? statusView(connection) : key.waiting ? waitingView(connection, now()) : keyView(key.service, connection, key.settings, now());
    if (!key.notice && !starting) key.needsLogin = view.needsLogin === true;
    const svg = renderKey(view, key.settings);
    if (svg === key.lastImage) return;
    key.lastImage = svg;
    deck.setImage(context, svg);
  }
  const renderAll = () => { for (const context of keys.keys()) render(context); };

  // What the リマインダー key shows. A failure is shown when there is no list yet or after two failures in a row;
  // a single failure keeps the previous list. The command and work folder are plugin-wide (global) settings: they stay
  // on this PC and do not travel with an exported profile, so a profile from someone else runs nothing.
  const reminderSet = () => settingsReceived && reminderSettings.command !== '' && reminderSettings.workdir !== '';
  function reminderState(context) {
    const r = reminders.get(context);
    const item = r.items && r.items[r.index];
    const status = !settingsReceived ? 'loading' : !reminderSet() ? 'unset' : r.reason !== null ? 'failed' : r.items === null ? 'loading' : 'ready';
    return { status, items: r.items, index: r.index, reason: r.reason, alert: r.alert !== null && !!item && item.line === r.alert };
  }
  // An item whose time came since the clock was last looked at becomes the one on show, in the warning colour. The
  // last list is used also while a failure is shown, so a time that comes then is shown once the script works again.
  function lookAtClock(context) {
    const r = reminders.get(context);
    if (!r) return;
    const time = now();
    if (r.items) {
      const item = crossed(r.items, r.lastSeen, time);
      if (item) { r.index = r.items.indexOf(item); r.alert = item.line; }
    }
    r.lastSeen = time;
    render(context);
  }
  async function refreshReminder(context) {
    const r = reminders.get(context);
    if (!r || r.running || !keys.has(context) || !reminderSet() || now() - reminderChangedAt < REMINDER_SETTLE_MS) return;
    r.running = true;
    let result;
    try { result = await runReminder(reminderSettings); } catch { result = null; }
    r.running = false;
    if (result && result.ok) {
      r.index = keepShown(r.items, r.index, result.items);
      r.items = result.items; r.failures = 0; r.reason = null;
      if (r.alert !== null && !r.items.some(item => item.line === r.alert)) r.alert = null;
    } else {
      r.failures++;
      if (r.items === null || r.failures >= 2) r.reason = (result && result.reason) || '';
    }
    lookAtClock(context);
  }
  function stopReminder(context) {
    const r = reminders.get(context);
    if (!r) return;
    for (const t of r.timers) timers.clearInterval(t);
    r.timers = [];
  }

  function poll() {
    if (pending) return pending;
    pending = (async () => {
      let result;
      // The pipe name may be a function: the Windows user SID is looked up again until it is found.
      try { result = await read(typeof pipe === 'function' ? pipe() : pipe); } catch { result = { kind: 'failed' }; }
      connection = nextConnection(connection, result);
      if (connection.status === 'connected') starting = false;
      pending = null;
      renderAll();
      // When Stream Deck starts (usually at sign-in) without the tray app, start it once in the background.
      // Polling begins when a key first appears, so a key shown later (another page, a folder) does not start it:
      // the user may have closed the tray app on purpose. A key press still starts it. The いまやってること key reads the
      // values too but never starts the tray app, so the check waits for a key that may.
      if (!startChecked && connection.status !== 'loading' && [...keys.values()].some(k => !k.nowDoing && !k.reminder)) {
        startChecked = true;
        startWanted = connection.status === 'disconnected';
        await autoStart();
      }
    })();
    return pending;
  }

  function showNotice(context) {
    const key = keys.get(context);
    if (!key) return;
    key.notice = 'アプリの場所を設定';
    deck.showAlert(context);
    render(context);
    timers.setTimeout(() => { const current = keys.get(context); if (current) { current.notice = null; render(context); } }, NOTICE_MS);
  }

  // The app path set by hand comes with the global settings, which may arrive after the first poll:
  // the start waits for them, so it starts the copy the user chose and not the one in the location file.
  async function autoStart() {
    if (!startWanted || !settingsReceived) return;
    startWanted = false;
    if (connection.status === 'disconnected' && now() - startedAt <= START_WINDOW_MS) await startTray([location.BACKGROUND_START], null);
  }

  // Starts the tray app and looks for it again after 2, 5 and 10 s. For a press (`context`), a missing or failed
  // start is shown on that key; the start when Stream Deck starts stays quiet and leaves 未接続.
  async function startTray(args, context) {
    const file = resolveAppPath(manualPath);
    if (!file) { if (context) showNotice(context); return; }
    starting = true;
    const run = ++startRun;
    renderAll();
    try { await launchApp(file, args); } catch { if (run === startRun) { starting = false; renderAll(); } if (context) showNotice(context); return; }
    // Only the latest start may end 起動中: a timer left from an earlier start must not cut a later one short.
    RELAUNCH_POLLS_MS.forEach((ms, i) => timers.setTimeout(() => {
      background(poll().then(() => {
        if (i === RELAUNCH_POLLS_MS.length - 1 && starting && run === startRun) { starting = false; renderAll(); }
      }));
    }, ms));
  }

  async function press(context, long) {
    const key = keys.get(context);
    if (!key) return;
    // The いまやってること key starts the app's own short window process, short or long press, whether or not
    // the tray app is running or starting; it never starts the tray app.
    if (key.nowDoing) {
      const file = resolveAppPath(manualPath);
      if (!file) { showNotice(context); return; }
      try { await launchApp(file, [location.NOW_DOING]); } catch { showNotice(context); return; }
      deck.showOk(context);
      return;
    }
    // The リマインダー key: a short press shows the next item (and runs the script again in the background); a long press
    // opens today's diary and the app's まだのこと window. Neither depends on or starts the tray app.
    if (key.reminder) {
      if (long) {
        const file = resolveAppPath(manualPath);
        if (!file) { showNotice(context); return; }
        try { await launchApp(file, [location.REMINDER_NOTE]); } catch { showNotice(context); return; }
        deck.showOk(context);
        return;
      }
      const r = reminders.get(context);
      if (r && r.items && r.items.length > 0 && r.reason === null) { r.index = (r.index + 1) % r.items.length; r.alert = null; render(context); }
      background(refreshReminder(context));
      return;
    }
    // While the tray app is starting, presses are ignored so a second press does not start it again.
    if (starting) return;
    if (connection.status === 'disconnected') { await startTray([], context); return; }
    // The AIの状況 key opens the status page of the company with the problem; only the two fixed pages can open.
    // The 対応待ち key opens the app of the longest wait (or the newest finished item); only the four fixed links can open.
    if (key.waiting) {
      const items = connection.snapshot && connection.snapshot.waiting ? connection.snapshot.waiting.items : [];
      const app = items.length ? items[0].app : null;
      if (app && Object.prototype.hasOwnProperty.call(APP_LINKS, app)) deck.openUrl(APP_LINKS[app]);
      return;
    }
    if (key.status) {
      const page = connection.snapshot && connection.snapshot.status && connection.snapshot.status.page;
      deck.openUrl(STATUS_PAGES.includes(page) ? page : STATUS_PAGES[0]);
      return;
    }
    // A key showing 要ログイン starts that service's official login through the tray app.
    if (!long && key.needsLogin) {
      const file = resolveAppPath(manualPath);
      if (!file) { showNotice(context); return; }
      try { await launchApp(file, ['--login-' + key.service.toLowerCase()]); } catch { showNotice(context); }
      return;
    }
    key.settings = long ? { ...key.settings, palette: nextPalette(key.settings.palette) } : { ...key.settings, style: nextStyle(key.settings.style) };
    deck.setSettings(context, key.settings);
    render(context);
  }

  async function handle(message) {
    const event = message && message.event, context = message && message.context;
    const payload = (message && message.payload) || {};
    switch (event) {
      case 'willAppear': {
        const service = ACTIONS[message.action];
        // The いまやってること key reads the tray app's values for its last record (its picture stays fixed without them),
        // but never starts the tray app.
        if (message.action === NOW_DOING_ACTION) {
          keys.set(context, { service: null, title: '', nowDoing: true, settings: STATUS_SETTINGS, notice: null, lastImage: null, pressedAt: null });
          render(context);
          if (!interval) { interval = timers.setInterval(() => { background(poll()); }, POLL_MS); await poll(); }
          return;
        }
        // The リマインダー key runs the user's script itself and does not poll (or start) the tray app either.
        if (message.action === REMINDER_ACTION) {
          let r = reminders.get(context);
          if (!r) { r = { items: null, index: 0, alert: null, failures: 0, reason: null, lastSeen: now(), running: false, timers: [] }; reminders.set(context, r); }
          stopReminder(context);
          keys.set(context, { service: null, title: '', reminder: true, settings: STATUS_SETTINGS, notice: null, lastImage: null, pressedAt: null });
          r.timers = [timers.setInterval(() => { background(refreshReminder(context)); }, REMINDER_RUN_MS), timers.setInterval(() => lookAtClock(context), REMINDER_CLOCK_MS)];
          lookAtClock(context);
          background(refreshReminder(context));
          return;
        }
        if (message.action === WAITING_ACTION) {
          keys.set(context, { service: null, title: WAITING_TITLE, waiting: true, settings: STATUS_SETTINGS, notice: null, lastImage: null, pressedAt: null });
        } else if (message.action === STATUS_ACTION) {
          keys.set(context, { service: null, title: STATUS_TITLE, status: true, settings: STATUS_SETTINGS, notice: null, lastImage: null, pressedAt: null });
        } else {
          if (!service) return;
          const raw = payload.settings || {}, settings = normalizeKeySettings(service, raw);
          keys.set(context, { service, title: service, status: false, settings, notice: null, lastImage: null, pressedAt: null });
          // Saving normalized values keeps the settings panel and the key in agreement.
          if (SETTING_KEYS.some(name => raw[name] !== settings[name])) deck.setSettings(context, settings);
        }
        render(context);
        if (!interval) { interval = timers.setInterval(() => { background(poll()); }, POLL_MS); await poll(); }
        return;
      }
      case 'willDisappear':
        stopReminder(context);
        keys.delete(context);
        if (interval && ![...keys.values()].some(k => !k.reminder)) { timers.clearInterval(interval); interval = null; }
        return;
      case 'didReceiveSettings': {
        const key = keys.get(context);
        // A リマインダー key's own settings are never used: a command must come from this PC's plugin-wide settings.
        if (!key || key.status || key.waiting || key.nowDoing || key.reminder) return;
        key.settings = normalizeKeySettings(key.service, payload.settings);
        render(context);
        return;
      }
      case 'didReceiveGlobalSettings': {
        const settings = payload.settings || {};
        manualPath = typeof settings.appPath === 'string' ? settings.appPath : '';
        const next = normalizeReminderSettings({ command: settings.reminderCommand, workdir: settings.reminderWorkdir });
        // The settings Stream Deck sends at start run at once; a change made later (the panel saves while typing) runs
        // on every reminder key on show once it has stayed the same for REMINDER_SETTLE_MS.
        const changed = settingsReceived && (next.command !== reminderSettings.command || next.workdir !== reminderSettings.workdir);
        reminderSettings = next;
        settingsReceived = true;
        const refreshShown = () => { for (const [shownContext, key] of keys) if (key.reminder) { render(shownContext); background(refreshReminder(shownContext)); } };
        if (changed) {
          reminderChangedAt = now();
          for (const [shownContext, key] of keys) if (key.reminder) render(shownContext);
          timers.setTimeout(() => { if (now() - reminderChangedAt >= REMINDER_SETTLE_MS) refreshShown(); }, REMINDER_SETTLE_MS);
        } else refreshShown();
        await autoStart();
        return;
      }
      case 'keyDown': {
        const key = keys.get(context);
        if (key) key.pressedAt = now();
        return;
      }
      case 'keyUp': {
        const key = keys.get(context);
        if (!key) return;
        const long = key.pressedAt !== null && now() - key.pressedAt > LONG_PRESS_MS;
        key.pressedAt = null;
        await press(context, long);
        return;
      }
      default:
    }
  }

  return { handle, poll };
}

function main() {
  const args = parseArgs(process.argv.slice(2));
  const deck = new StreamDeck(args);
  let sid = null;
  const file = location.locationFile();
  const plugin = createPlugin({
    deck, pipe: () => { if (!sid) sid = userSid(); return pipeName(sid); }, readSnapshot,
    resolveAppPath: manual => location.resolveAppPath(manual, file),
    launchApp: (file, args) => location.launchApp(file, undefined, args),
    runReminder: settings => runReminderScript(settings, {
      spawn: childProcess.spawn,
      isDirectory: folder => { try { return fs.statSync(folder).isDirectory(); } catch { return false; } },
      timers: { setTimeout, clearTimeout },
    }),
    timers: { setInterval, clearInterval, setTimeout },
  });
  for (const event of ['willAppear', 'willDisappear', 'didReceiveSettings', 'didReceiveGlobalSettings', 'keyDown', 'keyUp'])
    deck.on(event, message => { plugin.handle(message).catch(() => {}); });
  deck.connect();
  deck.getGlobalSettings();
}

module.exports = { createPlugin, main };
