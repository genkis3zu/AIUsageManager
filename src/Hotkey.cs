using System;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace AIUsageManager
{
    // The shortcut key that opens the いまやってること window, from settings.ini (now_doing_hotkey=Ctrl+Alt+N).
    internal sealed class NowDoingHotkey
    {
        public const int Alt = 1, Control = 2, Shift = 4, Win = 8;
        public int Modifiers;
        public Keys Key;
        public string Text;
        // DoubleCtrl, DoubleLeftCtrl, DoubleRightCtrl, DoubleShift, DoubleLeftShift, DoubleRightShift, DoubleAlt,
        // DoubleLeftAlt or DoubleRightAlt: the key pressed twice opens the window (found by a keyboard hook, not
        // registered with Windows). None for Ctrl+Alt+N and the like.
        public DoubleTapKey Double;

        static readonly string[] DoubleNames = { "DoubleCtrl", "DoubleLeftCtrl", "DoubleRightCtrl", "DoubleShift", "DoubleLeftShift", "DoubleRightShift", "DoubleAlt", "DoubleLeftAlt", "DoubleRightAlt" };
        static readonly DoubleTapKey[] DoubleKeys = { DoubleTapKey.Ctrl, DoubleTapKey.LeftCtrl, DoubleTapKey.RightCtrl, DoubleTapKey.Shift, DoubleTapKey.LeftShift, DoubleTapKey.RightShift,
            DoubleTapKey.Alt, DoubleTapKey.LeftAlt, DoubleTapKey.RightAlt };

        // One of the nine double presses, or at least one of Ctrl, Alt or Win (Shift alone would take a key away from
        // typing) and one key: A–Z, 0–9, F1–F24 or Space. Null when the text is not like that.
        public static NowDoingHotkey Parse(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            for (int i = 0; i < DoubleNames.Length; i++)
                if (string.Equals(text.Trim(), DoubleNames[i], StringComparison.OrdinalIgnoreCase)) return new NowDoingHotkey { Double = DoubleKeys[i], Key = Keys.None, Text = text.Trim() };
            int modifiers = 0;
            Keys key = Keys.None;
            foreach (string raw in text.Split('+'))
            {
                string part = raw.Trim().ToUpperInvariant();
                if (part == "CTRL" || part == "CONTROL") modifiers |= Control;
                else if (part == "ALT") modifiers |= Alt;
                else if (part == "SHIFT") modifiers |= Shift;
                else if (part == "WIN") modifiers |= Win;
                else if (key != Keys.None) return null;
                else if (part.Length == 1 && part[0] >= 'A' && part[0] <= 'Z') key = (Keys)part[0];
                else if (part.Length == 1 && part[0] >= '0' && part[0] <= '9') key = Keys.D0 + (part[0] - '0');
                else if (part == "SPACE") key = Keys.Space;
                else if (part.Length >= 2 && part[0] == 'F')
                {
                    int number;
                    if (!int.TryParse(part.Substring(1), NumberStyles.None, CultureInfo.InvariantCulture, out number) || number < 1 || number > 24) return null;
                    key = Keys.F1 + (number - 1);
                }
                else return null;
            }
            if (key == Keys.None || (modifiers & (Control | Alt | Win)) == 0) return null;
            return new NowDoingHotkey { Modifiers = modifiers, Key = key, Text = text.Trim() };
        }

        // What the settings window shows when there is no key.
        public const string NoKey = "なし";
        // What the settings window shows for each double press, in the order of DoubleNames (the order ▲▼ goes through).
        static readonly string[] DoubleLabels = { "Ctrl × 2回", "左Ctrl × 2回", "右Ctrl × 2回", "Shift × 2回", "左Shift × 2回", "右Shift × 2回", "Alt × 2回", "左Alt × 2回", "右Alt × 2回" };

        static int DoubleIndex(string value)
        {
            if (value == null) return -1;
            for (int i = 0; i < DoubleNames.Length; i++)
                if (string.Equals(value.Trim(), DoubleNames[i], StringComparison.OrdinalIgnoreCase)) return i;
            return -1;
        }

        // The key as the settings window shows it: なし, 右Ctrl × 2回 or Ctrl+Alt+N. A value that cannot be read is shown as written.
        public static string Display(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return NoKey;
            int index = DoubleIndex(value);
            if (index >= 0) return DoubleLabels[index];
            NowDoingHotkey key = Parse(value);
            return key != null ? Canonical(key) : value.Trim();
        }

        // Ctrl, Alt, Shift and Win in this order, then the key, joined with +: Ctrl+Alt+N, Alt+Shift+1, Shift+Win+F12.
        public static string Canonical(NowDoingHotkey key)
        {
            string text = "";
            if ((key.Modifiers & Control) != 0) text += "Ctrl+";
            if ((key.Modifiers & Alt) != 0) text += "Alt+";
            if ((key.Modifiers & Shift) != 0) text += "Shift+";
            if ((key.Modifiers & Win) != 0) text += "Win+";
            return text + KeyName(key.Key);
        }

        // A–Z, 0–9, F1–F24 and Space as settings.ini writes them; null for any other key.
        static string KeyName(Keys key)
        {
            if (key >= Keys.A && key <= Keys.Z) return ((char)key).ToString();
            if (key >= Keys.D0 && key <= Keys.D9) return ((char)('0' + (key - Keys.D0))).ToString();
            if (key >= Keys.F1 && key <= Keys.F24) return "F" + (key - Keys.F1 + 1).ToString(CultureInfo.InvariantCulture);
            if (key == Keys.Space) return "Space";
            return null;
        }

        // The settings.ini value for a combination pressed in the settings window's key box, or null when the window does not
        // record it. It takes two or more of Ctrl, Alt and Shift: one alone (Ctrl+C, Ctrl+V, Alt+F4) is what other apps rely
        // on, and taking it with RegisterHotKey would stop copy and paste everywhere. Win is never recorded: Windows uses most
        // Win combinations before an app sees them.
        public static string Recorded(Keys keyData, bool winDown)
        {
            if (winDown) return null;
            int modifiers = 0, count = 0;
            if ((keyData & Keys.Control) != 0) { modifiers |= Control; count++; }
            if ((keyData & Keys.Alt) != 0) { modifiers |= Alt; count++; }
            if ((keyData & Keys.Shift) != 0) { modifiers |= Shift; count++; }
            Keys key = keyData & Keys.KeyCode;
            if (count < 2 || KeyName(key) == null) return null;
            return Canonical(new NowDoingHotkey { Modifiers = modifiers, Key = key });
        }

        // ▲ (-1) and ▼ (+1) in the settings window: the next double press, going round. From a value that is not a double
        // press (none, a shortcut key, a value written wrongly) both start at the first one.
        public static string Step(string value, int direction)
        {
            int index = DoubleIndex(value);
            if (index < 0) return DoubleNames[0];
            int count = DoubleNames.Length;
            return DoubleNames[((index + direction) % count + count) % count];
        }

        // What the tray says when the setting cannot be used; null when there is nothing to say.
        public static string Problem(string text, NowDoingHotkey parsed, bool registered)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            if (parsed == null) return "settings.ini の now_doing_hotkey「" + text.Trim() + "」の書き方が違います（例: Ctrl+Alt+N、DoubleCtrl）";
            if (!registered && parsed.Double != DoubleTapKey.None) return "「" + parsed.Text + "」を使えませんでした（キーボードの入力を受け取れません）";
            if (!registered) return "ショートカット「" + parsed.Text + "」は、ほかのアプリが使っているため使えません";
            return null;
        }
    }

    // Registers one shortcut key with Windows (RegisterHotKey) and calls back when it is pressed. Windows tells this
    // window only that this one combination was pressed; no other key presses reach it.
    internal sealed class HotkeyWindow : NativeWindow, IDisposable
    {
        const int WM_HOTKEY = 0x0312, MOD_NOREPEAT = 0x4000, Id = 1;
        readonly Action pressed;
        public bool Registered { get; private set; }

        public HotkeyWindow(NowDoingHotkey hotkey, Action pressed)
        {
            this.pressed = pressed;
            // A message-only window: it is never shown.
            CreateHandle(new CreateParams { Parent = new IntPtr(-3) });
            Registered = RegisterHotKey(Handle, Id, hotkey.Modifiers | MOD_NOREPEAT, (int)hotkey.Key);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_HOTKEY && m.WParam == (IntPtr)Id) { pressed(); return; }
            base.WndProc(ref m);
        }

        public void Dispose()
        {
            if (Handle != IntPtr.Zero)
            {
                if (Registered) UnregisterHotKey(Handle, Id);
                DestroyHandle();
            }
            Registered = false;
        }

        [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr hwnd, int id, int modifiers, int key);
        [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr hwnd, int id);
    }
}
