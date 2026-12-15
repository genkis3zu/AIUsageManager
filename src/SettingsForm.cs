using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace AIUsageManager
{
    // The settings the settings window shows and applies.
    internal sealed class SettingsValues
    {
        // now_doing_hotkey as settings.ini writes it; null for no key.
        public string Hotkey;
        public ThemeMode Theme;
        public NotificationMode Notifications;
        public WaitingNoticeMode Waiting;
        public bool StartAtSignIn;

        public SettingsValues Copy()
        {
            return new SettingsValues { Hotkey = Hotkey, Theme = Theme, Notifications = Notifications, Waiting = Waiting, StartAtSignIn = StartAtSignIn };
        }
        public bool Same(SettingsValues other)
        {
            return other != null && SameHotkey(Hotkey, other.Hotkey) && Theme == other.Theme && Notifications == other.Notifications &&
                Waiting == other.Waiting && StartAtSignIn == other.StartAtSignIn;
        }
        // Spaces around it and upper or lower case do not count; null and an empty value are the same (no key).
        public static bool SameHotkey(string a, string b)
        {
            string left = string.IsNullOrWhiteSpace(a) ? "" : a.Trim(), right = string.IsNullOrWhiteSpace(b) ? "" : b.Trim();
            return string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
        }
    }

    // What went wrong when the settings were applied; all null when everything was applied and saved.
    internal sealed class SettingsOutcome
    {
        public string HotkeyProblem { get; set; }
        public string SaveProblem { get; set; }
        public string StartupProblem { get; set; }
        public bool Succeeded { get { return HotkeyProblem == null && SaveProblem == null && StartupProblem == null; } }
    }

    // What the settings window asks of the tray app.
    internal interface ISettingsHost
    {
        SettingsValues Current();
        // Why the key in use does not work; null when it works or there is none.
        string HotkeyProblem { get; }
        bool CanStartAtSignIn { get; }
        ThemePalette Palette { get; }
        SettingsOutcome Apply(SettingsValues wanted);
        // While the key box is chosen the input window's key is stopped, so that pressing it is recorded instead.
        void PauseHotkey();
        void ResumeHotkey();
    }

    // The key box: a key pressed in it goes to the settings window first (see SettingsForm.RecordKey), never to the text.
    internal sealed class HotkeyBox : TextBox
    {
        public Func<Keys, bool, bool> Pressed;
        // Ctrl, Shift or Alt pressed and let go on its own, with the double press it stands for (DoubleLeftAlt and so on).
        public Action<string> PressedAlone;
        string alone;
        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            alone = NowDoingHotkey.Alone(alone, keyData, msg.LParam.ToInt64() & 0xFFFFFFFF);
            if (Pressed != null && Pressed(keyData, WinDown())) return true;
            return base.ProcessCmdKey(ref msg, keyData);
        }
        protected override void OnKeyUp(KeyEventArgs e)
        {
            base.OnKeyUp(e);
            if (alone == null || ModifierKeys != Keys.None) return;
            string name = alone;
            alone = null;
            if (PressedAlone != null) PressedAlone(name);
        }
        static bool WinDown() { return (GetKeyState(0x5B) & 0x8000) != 0 || (GetKeyState(0x5C) & 0x8000) != 0; }
        [DllImport("user32.dll")] static extern short GetKeyState(int key);
    }

    // 設定: the input window's key, the theme, the two kinds of notice and starting at sign-in, in one window.
    internal sealed class SettingsForm : Form
    {
        public const string KeyHint = NowDoingHotkey.RecordRule + "2回押しは、欄の右の ▲▼ で選びます。押しても入らないときは、ほかのアプリがその組み合わせを使っています。";
        public const string SaveFailed = "設定を保存できませんでした。今回の起動中のみ適用します。";
        static readonly ThemeMode[] Themes = { ThemeMode.System, ThemeMode.Light, ThemeMode.Dark };
        static readonly NotificationMode[] Notices = { NotificationMode.All, NotificationMode.Thresholds, NotificationMode.Off };
        static readonly WaitingNoticeMode[] Waits = { WaitingNoticeMode.Standard, WaitingNoticeMode.Frequent, WaitingNoticeMode.Off };
        // Layout in 96-DPI units; everything is multiplied by the screen's scale.
        const float Width96 = 460, Height96 = 322, Pad = 16, FieldLeft = 150;

        readonly ISettingsHost host;
        readonly HotkeyBox keyBox = new HotkeyBox();
        readonly Label keyLabel = new Label(), keyNote = new Label(), themeLabel = new Label(), noticeLabel = new Label(), waitingLabel = new Label(), status = new Label();
        readonly ComboBox themeChoice = new ComboBox(), noticeChoice = new ComboBox(), waitingChoice = new ComboBox();
        readonly CheckBox startChoice = new CheckBox();
        readonly Button ok = new Button(), cancel = new Button(), apply = new Button(), clear = new Button(), up = new Button(), down = new Button();
        readonly ToolTip tips = new ToolTip();
        readonly Icon icon = Artwork.TrayIcon();
        readonly List<Font> fonts = new List<Font>();
        ThemePalette palette;
        SettingsValues applied;
        // keyProblem: why the key in use does not work. refusal: why the last key pressed in the key box was not recorded.
        string hotkey, keyProblem, refusal;
        bool paused, choosing;
        float scale;

        public SettingsForm(ISettingsHost host)
        {
            this.host = host;
            Text = "設定"; AccessibleName = Text; Icon = icon; AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false; ShowInTaskbar = true;
            StartPosition = FormStartPosition.CenterScreen; KeyPreview = false;
            keyLabel.Text = "入力窓を開くキー"; themeLabel.Text = "テーマ"; noticeLabel.Text = "使用量の通知"; waitingLabel.Text = "対応待ちの通知";
            foreach (Label label in new[] { keyLabel, themeLabel, noticeLabel, waitingLabel, keyNote, status }) { label.UseMnemonic = false; label.AutoSize = false; }
            keyLabel.TextAlign = themeLabel.TextAlign = noticeLabel.TextAlign = waitingLabel.TextAlign = ContentAlignment.MiddleLeft;
            keyBox.ReadOnly = true; keyBox.ImeMode = ImeMode.Disable; keyBox.ShortcutsEnabled = false; keyBox.TabStop = true;
            keyBox.AccessibleName = keyLabel.Text; keyBox.Pressed = RecordKey;
            keyBox.PressedAlone = name => Refuse(NowDoingHotkey.DoubleHint(name));
            keyBox.GotFocus += (s, e) => Pause();
            keyBox.LostFocus += (s, e) => Resume();
            themeChoice.Items.AddRange(new object[] { "Windowsに合わせる", "ライト", "ダーク" });
            noticeChoice.Items.AddRange(new object[] { "上限・急増・到達予測", "90%・95%・100%のみ", "通知しない（画面には表示）" });
            waitingChoice.Items.AddRange(new object[] { "3分後、その後10分ごと", "1分後、その後5分ごと", "通知しない" });
            themeChoice.AccessibleName = themeLabel.Text; noticeChoice.AccessibleName = noticeLabel.Text; waitingChoice.AccessibleName = waitingLabel.Text;
            foreach (ComboBox choice in new[] { themeChoice, noticeChoice, waitingChoice })
            {
                choice.DropDownStyle = ComboBoxStyle.DropDownList; choice.FlatStyle = FlatStyle.Flat;
                choice.SelectedIndexChanged += (s, e) => Changed();
            }
            startChoice.Text = "Windowsのサインイン時に起動"; startChoice.UseMnemonic = false; startChoice.Visible = host.CanStartAtSignIn;
            startChoice.CheckedChanged += (s, e) => Changed();
            ok.Text = "OK"; cancel.Text = "キャンセル"; apply.Text = "適用(&A)"; clear.Text = "クリア"; up.Text = "▲"; down.Text = "▼";
            up.AccessibleName = "前の2回押し"; down.AccessibleName = "次の2回押し"; clear.AccessibleName = "キーをなしにする";
            tips.SetToolTip(up, "2回押しを選ぶ（前へ）"); tips.SetToolTip(down, "2回押しを選ぶ（次へ）");
            foreach (Button button in new[] { ok, cancel, clear, up, down }) button.UseMnemonic = false;
            ok.Click += (s, e) => { if (!apply.Enabled || ApplyChanges().Succeeded) Close(); };
            cancel.Click += (s, e) => Close();
            apply.Click += (s, e) => ApplyChanges();
            clear.Click += (s, e) => SetHotkey(null);
            up.Click += (s, e) => SetHotkey(NowDoingHotkey.Step(hotkey, -1));
            down.Click += (s, e) => SetHotkey(NowDoingHotkey.Step(hotkey, 1));
            AcceptButton = ok; CancelButton = cancel;
            Controls.AddRange(new Control[] { keyLabel, keyBox, up, down, clear, keyNote, themeLabel, themeChoice, noticeLabel, noticeChoice,
                waitingLabel, waitingChoice, startChoice, status, ok, cancel, apply });
            FormClosed += (s, e) => Resume();
            // The window opens on OK, not on the key box: choosing the key box stops the input window's key, and that is
            // for when the person goes there to record a key.
            ActiveControl = ok;
            applied = host.Current();
            keyProblem = host.HotkeyProblem;
            Choose(applied);
            ApplyPalette(host.Palette);
            Arrange();
        }

        public SettingsValues Chosen
        {
            get
            {
                return new SettingsValues { Hotkey = hotkey, Theme = Pick(Themes, themeChoice, applied.Theme), Notifications = Pick(Notices, noticeChoice, applied.Notifications),
                    Waiting = Pick(Waits, waitingChoice, applied.Waiting), StartAtSignIn = startChoice.Checked };
            }
        }
        public TextBox KeyBox { get { return keyBox; } }
        public Label KeyNote { get { return keyNote; } }
        public Label Status { get { return status; } }
        public ComboBox ThemeChoice { get { return themeChoice; } }
        public ComboBox NoticeChoice { get { return noticeChoice; } }
        public ComboBox WaitingChoice { get { return waitingChoice; } }
        public CheckBox StartChoice { get { return startChoice; } }
        public Button OkButton { get { return ok; } }
        public Button CancelChoice { get { return cancel; } }
        public Button ApplyButton { get { return apply; } }
        public Button ClearButton { get { return clear; } }
        public Button UpButton { get { return up; } }
        public Button DownButton { get { return down; } }
        // The key box is chosen and the input window's key is stopped.
        public bool Recording { get { return paused; } }

        static T Pick<T>(T[] values, ComboBox choice, T fallback) { return choice.SelectedIndex >= 0 ? values[choice.SelectedIndex] : fallback; }

        // Shows these values in the box and the choices.
        public void Choose(SettingsValues values)
        {
            choosing = true;
            try
            {
                hotkey = string.IsNullOrWhiteSpace(values.Hotkey) ? null : values.Hotkey.Trim();
                keyBox.Text = NowDoingHotkey.Display(hotkey);
                refusal = null;
                themeChoice.SelectedIndex = Array.IndexOf(Themes, values.Theme);
                noticeChoice.SelectedIndex = Array.IndexOf(Notices, values.Notifications);
                waitingChoice.SelectedIndex = Array.IndexOf(Waits, values.Waiting);
                startChoice.Checked = values.StartAtSignIn;
            }
            finally { choosing = false; }
            Changed();
        }

        public void ApplyPalette(ThemePalette value)
        {
            palette = value;
            BackColor = value.Surface; ForeColor = value.Ink;
            foreach (Label label in new[] { keyLabel, themeLabel, noticeLabel, waitingLabel }) { label.BackColor = value.Surface; label.ForeColor = value.Ink; }
            keyNote.BackColor = value.Surface; status.BackColor = value.Surface; status.ForeColor = value.Warning;
            keyBox.BackColor = value.Hover; keyBox.ForeColor = value.Ink;
            foreach (ComboBox choice in new[] { themeChoice, noticeChoice, waitingChoice }) { choice.BackColor = value.Hover; choice.ForeColor = value.Ink; }
            startChoice.BackColor = value.Surface; startChoice.ForeColor = value.Ink;
            foreach (Button button in new[] { ok, cancel, apply, clear, up, down })
            {
                button.FlatStyle = FlatStyle.Flat; button.BackColor = value.Hover; button.ForeColor = value.Ink;
                button.FlatAppearance.BorderColor = value.Border; button.FlatAppearance.MouseOverBackColor = value.Track;
            }
            ShowNote();
            if (IsHandleCreated) ApplyTitleBar();
            Invalidate(true);
        }

        // A key pressed in the key box: true when the box takes it (it is recorded, or it does nothing there).
        internal bool RecordKey(Keys keyData, bool winDown)
        {
            Keys code = keyData & Keys.KeyCode;
            // Tab and Shift+Tab move to the next item, Enter is OK, Esc and Alt+F4 close the window.
            if (code == Keys.Tab && (keyData & (Keys.Control | Keys.Alt)) == 0) return false;
            if (keyData == Keys.Enter || keyData == Keys.Escape || keyData == (Keys.Alt | Keys.F4)) return false;
            string recorded = NowDoingHotkey.Recorded(keyData, winDown);
            if (recorded != null) SetHotkey(recorded);
            else
            {
                // A key it does not record says why; Ctrl, Shift or Alt on its own says it when let go (HotkeyBox.PressedAlone).
                string why = NowDoingHotkey.Refusal(keyData, winDown);
                if (why != null) Refuse(why);
            }
            // Anything else does nothing here, so Alt+letter never presses a button (適用(A)).
            return true;
        }

        void Refuse(string why)
        {
            refusal = why;
            ShowNote();
        }

        void SetHotkey(string value)
        {
            hotkey = value;
            keyBox.Text = NowDoingHotkey.Display(value);
            // A reason shown for the earlier key is about that key, not this one.
            keyProblem = null;
            refusal = null;
            ShowNote();
            Changed();
        }

        void Changed()
        {
            if (choosing) return;
            apply.Enabled = !Chosen.Same(applied) || host.HotkeyProblem != null;
        }

        void ShowNote()
        {
            keyNote.Text = refusal ?? keyProblem ?? KeyHint;
            if (palette != null) keyNote.ForeColor = refusal != null ? palette.Warning : keyProblem != null ? palette.Red : palette.Muted;
        }

        void Pause() { if (paused) return; paused = true; host.PauseHotkey(); }
        void Resume() { if (!paused) return; paused = false; host.ResumeHotkey(); }

        SettingsOutcome ApplyChanges()
        {
            // 適用 is turned off below. A focused control that is turned off hands the focus to the next one, which for the
            // last control is the key box, and that would stop the key just applied; OK takes the focus instead.
            if (apply.Focused) ok.Select();
            // The key is put back first, so that the tray app tries the new key with nothing of its own in the way.
            Resume();
            SettingsOutcome outcome = host.Apply(Chosen);
            applied = host.Current();
            keyProblem = outcome.HotkeyProblem ?? host.HotkeyProblem;
            Choose(applied);
            ApplyPalette(host.Palette);
            var problems = new List<string>();
            if (outcome.SaveProblem != null) problems.Add(outcome.SaveProblem);
            if (outcome.StartupProblem != null) problems.Add(outcome.StartupProblem);
            status.Text = string.Join("\n", problems);
            if (keyBox.Focused) Pause();
            return outcome;
        }

        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); ApplyTitleBar(); }
        protected override void OnDpiChanged(DpiChangedEventArgs e) { base.OnDpiChanged(e); Arrange(); }
        void ApplyTitleBar() { int dark = palette != null && palette.IsDark ? 1 : 0; DwmSetWindowAttribute(Handle, 20, ref dark, 4); }

        int Px(float value) { return (int)Math.Round(value * scale); }
        static Font Make(float size) { return new Font("Yu Gothic UI", size, FontStyle.Regular, GraphicsUnit.Pixel); }

        void Arrange()
        {
            // Fonts are made only when the scale changes, and kept until the window is disposed: a control keeps its old
            // Font object when it is given an equal one, so a font disposed here could still be drawn with.
            float next = DeviceDpi / 96f;
            if (next != scale)
            {
                scale = next;
                Font body = Make(13 * scale), small = Make(12 * scale);
                fonts.Add(body); fonts.Add(small);
                Font = body;
                foreach (Control control in Controls) control.Font = body;
                keyNote.Font = small; status.Font = small;
            }
            ClientSize = new Size(Px(Width96), Px(Height96));
            float right = Width96 - Pad, field = right - FieldLeft;
            keyLabel.SetBounds(Px(Pad), Px(16), Px(FieldLeft - Pad - 4), Px(26));
            keyBox.SetBounds(Px(FieldLeft), Px(16), Px(field - 126), Px(26));
            up.SetBounds(Px(right - 122), Px(15), Px(28), Px(28));
            down.SetBounds(Px(right - 92), Px(15), Px(28), Px(28));
            clear.SetBounds(Px(right - 60), Px(15), Px(60), Px(28));
            // Three lines of the small font, with room to spare: the hint takes three lines.
            keyNote.SetBounds(Px(Pad), Px(48), Px(right - Pad), Px(56));
            int row = 0;
            foreach (var pair in new[] { new KeyValuePair<Label, ComboBox>(themeLabel, themeChoice), new KeyValuePair<Label, ComboBox>(noticeLabel, noticeChoice), new KeyValuePair<Label, ComboBox>(waitingLabel, waitingChoice) })
            {
                float top = 108 + row * 34;
                pair.Key.SetBounds(Px(Pad), Px(top), Px(FieldLeft - Pad - 4), Px(26));
                pair.Value.SetBounds(Px(FieldLeft), Px(top), Px(field), Px(26));
                row++;
            }
            startChoice.SetBounds(Px(Pad), Px(212), Px(right - Pad), Px(26));
            status.SetBounds(Px(Pad), Px(242), Px(right - Pad), Px(34));
            apply.SetBounds(Px(right - 76), Px(282), Px(76), Px(30));
            cancel.SetBounds(Px(right - 76 - 6 - 84), Px(282), Px(84), Px(30));
            ok.SetBounds(Px(right - 76 - 6 - 84 - 6 - 76), Px(282), Px(76), Px(30));
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { tips.Dispose(); icon.Dispose(); }
            base.Dispose(disposing);
            if (disposing) foreach (Font font in fonts) font.Dispose();
        }

        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
    }
}
