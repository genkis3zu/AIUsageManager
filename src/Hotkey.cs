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
            int modifiers = Held(keyData), count = 0;
            foreach (int flag in new[] { Control, Alt, Shift }) if ((modifiers & flag) != 0) count++;
            Keys key = keyData & Keys.KeyCode;
            if (count < 2 || KeyName(key) == null) return null;
            return Canonical(new NowDoingHotkey { Modifiers = modifiers, Key = key });
        }

        // Ctrl, Alt and Shift held with a key pressed in the key box.
        static int Held(Keys keyData)
        {
            int modifiers = 0;
            if ((keyData & Keys.Control) != 0) modifiers |= Control;
            if ((keyData & Keys.Alt) != 0) modifiers |= Alt;
            if ((keyData & Keys.Shift) != 0) modifiers |= Shift;
            return modifiers;
        }

        // What the key box records, said under it; each reason a key is not recorded ends with it too.
        public const string RecordRule = "Ctrl・Alt・Shift のうち2つ以上と、英字・数字・F1〜F24・Space を一緒に押します。";

        // Why the key box does not record this key, said under the box in place of the hint. Null for a key it records, and
        // for Ctrl, Shift or Alt on its own: that may be the start of a combination, and is answered when it is let go
        // (see Alone and DoubleHint).
        public static string Refusal(Keys keyData, bool winDown)
        {
            Keys key = keyData & Keys.KeyCode;
            if (key == Keys.ControlKey || key == Keys.ShiftKey || key == Keys.Menu || Recorded(keyData, winDown) != null) return null;
            if (winDown || key == Keys.LWin || key == Keys.RWin) return "Win を含む組み合わせは使えません。";
            if (key == Keys.Back || key == Keys.Delete) return "キーをなしにするときは「クリア」を押します。";
            if (KeyName(key) == null) return "そのキーは使えません。" + RecordRule;
            return "「" + Canonical(new NowDoingHotkey { Modifiers = Held(keyData), Key = key }) + "」は使えません。" + RecordRule;
        }

        // The double press a Ctrl, Shift or Alt pressed in the key box stands for, kept from its key-down until it is let go.
        // before is the value so far; lParam is the key-down message's: the scan code in bits 16–23 (right Shift is 0x36),
        // bit 24 for right Ctrl and right Alt, bit 30 when the key is held down and repeats. Null once it is not on its own:
        // another key is pressed with it, or it was pressed while another was held.
        public static string Alone(string before, Keys keyData, long lParam)
        {
            Keys key = keyData & Keys.KeyCode;
            string name = key == Keys.ControlKey ? "Ctrl" : key == Keys.ShiftKey ? "Shift" : key == Keys.Menu ? "Alt" : null;
            if (name == null) return null;
            if ((lParam & 0x40000000) != 0) return before;
            Keys own = key == Keys.ControlKey ? Keys.Control : key == Keys.ShiftKey ? Keys.Shift : Keys.Alt;
            if (before != null || (keyData & Keys.Modifiers & ~own) != Keys.None) return null;
            bool right = key == Keys.ShiftKey ? ((lParam >> 16) & 0xFF) == 0x36 : (lParam & 0x1000000) != 0;
            return "Double" + (right ? "Right" : "Left") + name;
        }

        // What the key box says when Ctrl, Shift or Alt was pressed on its own and let go: 「左Alt × 2回」は… .
        public static string DoubleHint(string name) { return "「" + Display(name) + "」は、欄の右の ▲▼ で選びます。"; }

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
