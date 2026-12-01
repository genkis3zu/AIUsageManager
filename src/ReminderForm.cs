using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace AIUsageManager
{
    // One reading of the reminder script for the まだのこと window: the day and the diary it was read for, what was wrong
    // with the diary (then the script is not run), the script's result, and its items.
    internal sealed class ReminderListing
    {
        public DateTime Date;
        public string Note;
        public NowDoingFailure Failure;
        public NowDoingScriptResult Result;
        public List<ReminderItem> Items = new List<ReminderItem>();
    }

    // What the まだのこと window can do. List is null without now_doing_reminder (then Problem says so); Done is null
    // without now_doing_done (then there is no 済み).
    internal sealed class ReminderActions
    {
        public Func<CancellationToken, Task<ReminderListing>> List;
        // 着手: writes `[HH:MM]` and `📝 着手: <text>` to today's 日中ログ.
        public Func<string, NowDoingFailure> Start;
        // 済み: runs the 済み script with the diary of the list on show and the line as the script printed it.
        public Func<string, string, Task<NowDoingScriptResult>> Done;
        public Func<NowDoingFailure, string> Describe;
        public Func<string, bool> OpenNote;
        public Func<DateTime> Now = () => DateTime.Now;
        public string Problem;
        public int RefreshMs = 60000;
    }

    // Lists every まだのこと of the reminder script with its time, and lets one be started (着手) or marked done (済み).
    // It looks like the いまやってること window but does not stay on top.
    internal sealed class ReminderForm : Form
    {
        public const string NoItems = "まだのことはありません";
        public const string Written = "日誌に書きました";
        public const string DateChanged = "日付が変わりました。一覧を読み直します";
        public const string Running = "済みのスクリプトを動かしています…";
        public const string DoneFailed = "済みにできませんでした";
        public const int MaxRows = 20;
        // Layout in 96-DPI units; everything is multiplied by the screen's scale.
        const float Width96 = 560, Pad = 16, HeadHeight = 52, RowHeight = 36, FootHeight = 52, TimeWidth = 52, ButtonWidth = 56, Gap = 6;

        readonly ReminderActions actions;
        readonly ThemePalette palette;
        readonly Label heading = new Label(), page = new Label(), status = new Label();
        readonly Panel rows = new Panel();
        readonly Button openNote = new Button(), close = new Button();
        readonly ToolTip tips = new ToolTip();
        readonly System.Windows.Forms.Timer refresh = new System.Windows.Forms.Timer();
        readonly List<ReminderItem> items = new List<ReminderItem>();
        readonly List<Button> startButtons = new List<Button>(), doneButtons = new List<Button>();
        readonly List<KeyValuePair<Label, ReminderItem>> times = new List<KeyValuePair<Label, ReminderItem>>();
        ReminderListing listing;
        CancellationTokenSource reading;
        DateTime readAt;
        Font title, body, small;
        readonly List<Font> fonts = new List<Font>();
        float scale = 1;
        bool busy, reloadAfter, placed, failure, statusFromList;

        public ReminderForm(ReminderActions actions, ThemePalette palette)
        {
            this.actions = actions; this.palette = palette;
            Text = "まだのこと"; AccessibleName = Text; AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.None; MaximizeBox = false; MinimizeBox = false; DoubleBuffered = true;
            ShowInTaskbar = true; TopMost = false; StartPosition = FormStartPosition.Manual; KeyPreview = true;
            BackColor = palette.Surface; ForeColor = palette.Ink;
            heading.Text = "まだのこと"; heading.ForeColor = palette.Ink;
            page.ForeColor = palette.Muted; page.TextAlign = ContentAlignment.MiddleRight; page.AutoEllipsis = true;
            status.ForeColor = palette.Muted; status.TextAlign = ContentAlignment.MiddleLeft; status.AutoEllipsis = true;
            foreach (Label label in new[] { heading, page, status }) { label.BackColor = palette.Surface; label.UseMnemonic = false; }
            rows.AutoScroll = true; rows.BackColor = palette.Surface;
            openNote.Text = "日誌を開く"; close.Text = "閉じる";
            Style(openNote); Style(close);
            openNote.Click += (s, e) => OpenTheNote();
            close.Click += (s, e) => Close();
            CancelButton = close;
            Controls.Add(heading); Controls.Add(page); Controls.Add(rows); Controls.Add(status); Controls.Add(openNote); Controls.Add(close);
            refresh.Interval = Math.Max(1, actions.RefreshMs);
            refresh.Tick += (s, e) => { if (busy) { reloadAfter = true; return; } ReadList(); };
        }

        public IList<ReminderItem> Items { get { return items.AsReadOnly(); } }
        public IList<Button> StartButtons { get { return startButtons.AsReadOnly(); } }
        public IList<Button> DoneButtons { get { return doneButtons.AsReadOnly(); } }
        public string Status { get { return status.Text; } }
        public bool StatusIsFailure { get { return failure; } }
        public bool Busy { get { return busy; } }

        int Px(float value) { return (int)Math.Round(value * scale); }
        static Font Make(float size, bool bold) { return new Font("Yu Gothic UI", size, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel); }
        void Style(Button button)
        {
            button.FlatStyle = FlatStyle.Flat; button.UseMnemonic = false; button.Cursor = Cursors.Hand;
            button.BackColor = palette.Hover; button.ForeColor = palette.Ink;
            button.FlatAppearance.BorderColor = palette.Border; button.FlatAppearance.MouseOverBackColor = palette.Track;
        }
        string Describe(NowDoingFailure value) { return actions.Describe != null ? actions.Describe(value) : value.ToString(); }

        void SetStatus(string text, bool isFailure)
        {
            status.Text = text ?? ""; failure = isFailure; statusFromList = false;
            status.ForeColor = isFailure ? palette.Red : palette.Ink;
        }
        void SetListStatus(string text, bool isFailure)
        {
            SetStatus(text, isFailure); statusFromList = true;
            if (!isFailure) status.ForeColor = palette.Muted;
        }
        void SetButtons(bool enabled) { foreach (Button b in startButtons.Concat(doneButtons)) b.Enabled = enabled; }

        protected override void OnLoad(EventArgs e) { Arrange(); base.OnLoad(e); }
        protected override void OnDpiChanged(DpiChangedEventArgs e) { base.OnDpiChanged(e); Arrange(); BuildRows(); }
        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            placed = true;
            ForegroundWindow.Bring(Handle, false);
            if (actions.List == null) { SetStatus(actions.Problem ?? ReminderNote.MissingList, true); return; }
            ReadList();
            refresh.Start();
        }
        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            // While the 済み script runs (at most 10 s) the window waits for it.
            if (busy && e.CloseReason == CloseReason.UserClosing) e.Cancel = true;
            base.OnFormClosing(e);
        }
        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            refresh.Stop();
            // A reminder script that has not finished is stopped, not left running.
            if (reading != null) reading.Cancel();
            base.OnFormClosed(e);
        }
        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (disposing) { refresh.Dispose(); tips.Dispose(); foreach (Font f in fonts) f.Dispose(); fonts.Clear(); }
        }

        // Runs the reminder script in the background; a reading still running is stopped first.
        async void ReadList()
        {
            if (actions.List == null) return;
            if (reading != null) reading.Cancel();
            var mine = new CancellationTokenSource();
            reading = mine;
            ReminderListing result = await actions.List(mine.Token);
            if (IsDisposed || mine.IsCancellationRequested) return;
            listing = result;
            ShowListing();
        }

        void ShowListing()
        {
            readAt = actions.Now();
            string problem = null;
            if (listing.Failure != NowDoingFailure.None) problem = Describe(listing.Failure);
            else if (listing.Result == null || !listing.Result.Ok) problem = listing.Result == null ? "" : listing.Result.Reason ?? "";
            List<ReminderItem> next = problem == null ? listing.Items.Take(MaxRows).ToList() : new List<ReminderItem>();
            // The same lines as on show: the rows stay (with the scroll position and the keyboard focus), only the time
            // colours follow the clock.
            bool same = next.Count > 0 && times.Count == next.Count && next.Select(i => i.Line).SequenceEqual(items.Select(i => i.Line));
            items.Clear(); items.AddRange(next);
            if (problem != null) SetListStatus(problem, true);
            else if (items.Count == 0) SetListStatus(NoItems, false);
            else if (statusFromList) SetStatus("", false);
            page.Text = string.IsNullOrEmpty(listing.Note) ? "" : Path.GetFileNameWithoutExtension(listing.Note) + "　" + readAt.ToString("HH:mm", CultureInfo.InvariantCulture) + " 時点";
            if (same) { ColorTimes(); return; }
            Arrange();
            BuildRows();
        }
        void ColorTimes()
        {
            DateTime now = actions.Now();
            foreach (KeyValuePair<Label, ReminderItem> time in times) time.Key.ForeColor = ReminderList.IsDue(time.Value, now) ? palette.Warning : palette.Muted;
        }

        async void StartItem(ReminderItem item)
        {
            if (busy || listing == null || actions.Start == null) return;
            // The list on show was read for another day: 着手 would go to a diary other than the one listed.
            if (actions.Now().Date != listing.Date.Date) { SetStatus(DateChanged, false); ReadList(); return; }
            busy = true; SetButtons(false);
            NowDoingFailure result = await Task.Run(() => actions.Start(item.Text));
            busy = false; reloadAfter = false;
            if (IsDisposed) return;
            SetButtons(true);
            if (result == NowDoingFailure.None) SetStatus(Written, false); else SetStatus(Describe(result), true);
            ReadList();
        }

        async void DoneItem(ReminderItem item)
        {
            if (busy || listing == null || actions.Done == null) return;
            busy = true; SetButtons(false); SetStatus(Running, false);
            NowDoingScriptResult result = await actions.Done(listing.Note, item.Line);
            busy = false;
            if (IsDisposed) return;
            SetButtons(true);
            bool again = reloadAfter;
            reloadAfter = false;
            if (result.Ok) { SetStatus(FirstLine(result.Output), false); ReadList(); }
            else { SetStatus(string.IsNullOrEmpty(result.Reason) ? DoneFailed : result.Reason, true); if (again) ReadList(); }
        }
        static string FirstLine(string output) { return (output ?? "").Split('\n')[0].Trim(); }

        void OpenTheNote()
        {
            if (listing == null || actions.OpenNote == null) return;
            if (!actions.OpenNote(listing.Note)) SetStatus(Describe(NowDoingFailure.NoNote), true);
        }

        void Arrange()
        {
            // Fonts are made only when the scale changes, and kept until the window is disposed: a control keeps its old
            // Font object when it is given an equal one, so a font disposed here could still be drawn with.
            float next = DeviceDpi / 96f;
            if (title == null || next != scale)
            {
                scale = next;
                title = Make(17 * scale, true); body = Make(14 * scale, false); small = Make(12 * scale, false);
                fonts.Add(title); fonts.Add(body); fonts.Add(small);
                heading.Font = title; page.Font = small; status.Font = small; openNote.Font = small; close.Font = small;
            }
            Rectangle area = Screen.FromPoint(placed ? Location : Cursor.Position).WorkingArea;
            int width = Px(Width96), row = Px(RowHeight);
            int most = Math.Max(row, area.Height - Px(HeadHeight + FootHeight + 40));
            int listHeight = Math.Min(Math.Max(1, items.Count) * row, most);
            ClientSize = new Size(width, Px(HeadHeight) + listHeight + Px(FootHeight));
            heading.SetBounds(Px(Pad), Px(12), Px(140), Px(28));
            page.SetBounds(Px(Pad + 140), Px(12), width - Px(Pad * 2 + 140), Px(28));
            rows.SetBounds(0, Px(HeadHeight), width, listHeight);
            int foot = Px(HeadHeight) + listHeight + Px(12);
            close.SetBounds(width - Px(Pad + 72), foot, Px(72), Px(28));
            openNote.SetBounds(close.Left - Px(Gap + 96), foot, Px(96), Px(28));
            status.SetBounds(Px(Pad), foot, openNote.Left - Px(Pad + Gap), Px(28));
            if (!placed) Location = new Point(area.Left + (area.Width - Width) / 2, area.Top + (area.Height - Height) / 2);
            else Location = new Point(Math.Max(area.Left, Math.Min(Left, area.Right - Width)), Math.Max(area.Top, Math.Min(Top, area.Bottom - Height)));
            Invalidate();
        }

        // One row per item: the time (in the warning colour once it has come), the text, 着手 and 済み.
        void BuildRows()
        {
            rows.SuspendLayout();
            // The tooltips keep the controls they were given; they are let go before the old rows are disposed.
            tips.RemoveAll();
            foreach (Control old in rows.Controls.Cast<Control>().ToList()) old.Dispose();
            startButtons.Clear(); doneButtons.Clear(); times.Clear();
            rows.AutoScrollPosition = Point.Empty;
            int row = Px(RowHeight);
            int width = rows.Width - (items.Count * row > rows.Height ? SystemInformation.VerticalScrollBarWidth : 0);
            DateTime now = actions.Now();
            for (int i = 0; i < items.Count; i++)
            {
                ReminderItem item = items[i];
                int y = i * row, buttonTop = y + (row - Px(28)) / 2;
                var time = new Label { Text = item.Time ?? "", Font = body, BackColor = palette.Surface, UseMnemonic = false, TextAlign = ContentAlignment.MiddleLeft,
                    ForeColor = ReminderList.IsDue(item, now) ? palette.Warning : palette.Muted };
                time.SetBounds(Px(Pad), y, Px(TimeWidth), row);
                times.Add(new KeyValuePair<Label, ReminderItem>(time, item));
                int right = width - Px(Pad);
                Button done = null;
                if (actions.Done != null)
                {
                    done = new Button { Text = "済み", Font = small };
                    Style(done); done.AccessibleName = "済み: " + item.Text;
                    done.SetBounds(right - Px(ButtonWidth), buttonTop, Px(ButtonWidth), Px(28));
                    done.Click += (s, e) => DoneItem(item);
                    right = done.Left - Px(Gap);
                    doneButtons.Add(done);
                }
                var start = new Button { Text = "着手", Font = small };
                Style(start); start.AccessibleName = "着手: " + item.Text;
                start.SetBounds(right - Px(ButtonWidth), buttonTop, Px(ButtonWidth), Px(28));
                start.Click += (s, e) => StartItem(item);
                startButtons.Add(start);
                var text = new Label { Text = item.Text, Font = body, BackColor = palette.Surface, ForeColor = palette.Ink, UseMnemonic = false, AutoEllipsis = true,
                    TextAlign = ContentAlignment.MiddleLeft };
                int left = Px(Pad + TimeWidth);
                text.SetBounds(left, y, Math.Max(Px(40), start.Left - Px(Gap) - left), row);
                tips.SetToolTip(text, item.Text);
                rows.Controls.Add(time); rows.Controls.Add(text); rows.Controls.Add(start);
                if (done != null) rows.Controls.Add(done);
            }
            SetButtons(!busy);
            rows.ResumeLayout();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using (var pen = new Pen(palette.Separator)) e.Graphics.DrawLine(pen, Px(Pad), Px(HeadHeight) - 1, ClientSize.Width - Px(Pad), Px(HeadHeight) - 1);
            using (var pen = new Pen(palette.Border)) e.Graphics.DrawRectangle(pen, 0, 0, ClientSize.Width - 1, ClientSize.Height - 1);
        }
        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            // Rounded corners on Windows 11 and the dark frame in the dark theme, as in the tray popup.
            int round = 2, dark = palette.IsDark ? 1 : 0;
            DwmSetWindowAttribute(Handle, 33, ref round, 4); DwmSetWindowAttribute(Handle, 20, ref dark, 4);
        }
        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            // Without a title bar, the window is moved by dragging any empty part of it.
            if (m.Msg == 0x84 && m.Result == (IntPtr)1) m.Result = (IntPtr)2;
        }
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

        // One まだのこと window per user; a second start brings it forward through the signal instead of opening another.
        internal static string MutexName(string sid) { return "Local\\AIUsageManager.Reminder." + sid; }
        internal static string ShowEventName(string sid) { return "Local\\AIUsageManager.Reminder.Show." + sid; }

        // Runs `AIUsageManager.exe --reminder` (the tray menu) or `--reminder-note` (the Stream Deck key's long press, which
        // first opens today's diary in Obsidian), separate from the tray app.
        public static void Run(bool openNote)
        {
            string user;
            using (var identity = System.Security.Principal.WindowsIdentity.GetCurrent()) user = identity.User.Value;
            string folder = AppDomain.CurrentDomain.BaseDirectory;
            NowDoingSettings settings = NowDoingSettings.Load(Path.Combine(folder, "settings.ini"));
            string backup = NowDoingNote.BackupPath(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
            ReminderActions actions = Build(settings, backup, folder, () => DateTime.Now);
            if (openNote && !string.IsNullOrEmpty(settings.Note))
            {
                string note = NowDoingNote.NotePath(settings.Note, DateTime.Now);
                if (note != null) actions.OpenNote(note);
            }
            bool created;
            using (var show = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName(user)))
            using (var mutex = new Mutex(true, MutexName(user), out created))
            {
                if (!created)
                {
                    // This process was started by a key press or the tray menu, so it may let the open window come forward.
                    AllowSetForegroundWindow(-1);
                    show.Set();
                    return;
                }
                try
                {
                    Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
                    using (var form = new ReminderForm(actions, ThemePalette.Resolve(ThemeSettings.Default().Load())))
                    {
                        RegisteredWaitHandle waiting = ThreadPool.RegisterWaitForSingleObject(show, (state, timedOut) =>
                        {
                            // Also an ObjectDisposedException (a kind of InvalidOperationException) once the window is closed.
                            try { form.BeginInvoke((Action)form.ComeForward); }
                            catch (InvalidOperationException) { }
                        }, null, Timeout.Infinite, false);
                        try { Application.Run(form); }
                        finally { waiting.Unregister(null); }
                    }
                }
                finally { mutex.ReleaseMutex(); }
            }
        }
        void ComeForward()
        {
            if (IsDisposed) return;
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            ForegroundWindow.Bring(Handle, false);
        }
        [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int processId);

        // What the window can do with these settings: no list without now_doing_reminder, no 済み without now_doing_done.
        // The diary is decided again from the day at every reading, so a window left open past midnight reads the new day.
        internal static ReminderActions Build(NowDoingSettings settings, string backup, string appFolder, Func<DateTime> now)
        {
            string workdir = string.IsNullOrEmpty(settings.Workdir) ? appFolder : settings.Workdir;
            var actions = new ReminderActions
            {
                Now = now,
                Describe = value => NowDoingNote.Message(value, settings),
                Start = text =>
                {
                    DateTime at = now();
                    at = new DateTime(at.Year, at.Month, at.Day, at.Hour, at.Minute, 0);
                    return NowDoingNote.WriteEntry(settings, at, ReminderNote.StartEntry(at, text), backup);
                },
                OpenNote = note => !string.IsNullOrEmpty(note) && File.Exists(note) && NowDoingNote.OpenLink(ReminderNote.ObsidianLink(note))
            };
            if (settings.Reminder != null) actions.List = token => ReadListing(settings, workdir, now(), token);
            else actions.Problem = ReminderNote.MissingList;
            if (settings.Done != null)
                actions.Done = (note, line) => NowDoingScript.RunAsync(settings.Done, new[] { "--note", note, "--item", line }, workdir, NowDoingScriptLimits.After, CancellationToken.None);
            return actions;
        }

        static async Task<ReminderListing> ReadListing(NowDoingSettings settings, string workdir, DateTime day, CancellationToken token)
        {
            var listing = new ReminderListing { Date = day };
            if (string.IsNullOrEmpty(settings.Note)) { listing.Failure = NowDoingFailure.NoSetting; return listing; }
            listing.Note = NowDoingNote.NotePath(settings.Note, day);
            if (listing.Note == null) { listing.Failure = NowDoingFailure.BadSetting; return listing; }
            if (!File.Exists(listing.Note)) { listing.Failure = NowDoingFailure.NoNote; return listing; }
            listing.Result = await NowDoingScript.RunAsync(settings.Reminder, new[] { "--note", listing.Note }, workdir, NowDoingScriptLimits.List, token);
            if (listing.Result.Ok) listing.Items = ReminderList.Parse(listing.Result.Output);
            return listing;
        }
    }
}
