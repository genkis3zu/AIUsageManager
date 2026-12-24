using System;
using System.Drawing;
using System.IO;
using System.Security;
using System.Windows.Forms;
using Microsoft.Win32;

namespace AIUsageManager
{
    public enum ThemeMode { System, Light, Dark }

    internal sealed class ThemeSettings
    {
        readonly string path;
        public ThemeSettings(string path) { this.path = path; }
        public static ThemeSettings Default()
        { return new ThemeSettings(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "settings.ini")); }
        string ReadSettings()
        {
            try { return File.ReadAllText(path); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (SecurityException) { }
            return "";
        }
        public ThemeMode Load() { return ThemeIn(ReadSettings()); }
        public NotificationMode LoadNotifications() { return NotificationsIn(ReadSettings()); }
        public WaitingNoticeMode LoadWaiting() { return WaitingIn(ReadSettings()); }
        static ThemeMode ThemeIn(string text)
        {
            foreach(string line in text.Split('\n')) {
                if(line.Trim()=="theme=dark")return ThemeMode.Dark;
                if(line.Trim()=="theme=light")return ThemeMode.Light;
            }
            return ThemeMode.System;
        }
        static NotificationMode NotificationsIn(string text)
        {
            foreach(string line in text.Split('\n')) {
                if(line.Trim()=="notifications=off")return NotificationMode.Off;
                if(line.Trim()=="notifications=thresholds")return NotificationMode.Thresholds;
            }
            return NotificationMode.All;
        }
        static WaitingNoticeMode WaitingIn(string text)
        {
            foreach(string line in text.Split('\n')) {
                if(line.Trim()=="waiting=off")return WaitingNoticeMode.Off;
                if(line.Trim()=="waiting=frequent")return WaitingNoticeMode.Frequent;
            }
            return WaitingNoticeMode.Standard;
        }
        public bool Save(ThemeMode mode)
        { return Save(mode,null,null); }
        public bool SaveNotifications(NotificationMode mode)
        { return Save(null,mode,null); }
        public bool SaveWaiting(WaitingNoticeMode mode)
        { return Save(null,null,mode); }
        // null keeps the choice in the file. It comes from the same read as the lines written back, so a settings.ini that
        // cannot be read is not saved over with the defaults.
        bool Save(ThemeMode? newTheme,NotificationMode? newNotifications,WaitingNoticeMode? newWaiting)
        {
            try
            {
                // A settings.ini that is not UTF-8 is never rewritten: its other lines (such as a diary path in Japanese)
                // would be damaged. The choice then applies only until the app closes.
                string existing="";
                if (File.Exists(path)) {
                    byte[] bytes=File.ReadAllBytes(path);
                    bool bom=bytes.Length>=3&&bytes[0]==0xEF&&bytes[1]==0xBB&&bytes[2]==0xBF;
                    try { existing=new System.Text.UTF8Encoding(false,true).GetString(bytes,bom?3:0,bytes.Length-(bom?3:0)); }
                    catch (System.Text.DecoderFallbackException) { return false; }
                }
                ThemeMode mode=newTheme??ThemeIn(existing);
                NotificationMode notifications=newNotifications??NotificationsIn(existing);
                WaitingNoticeMode waiting=newWaiting??WaitingIn(existing);
                string value = mode == ThemeMode.Dark ? "dark" : mode == ThemeMode.Light ? "light" : "system";
                string alertValue=notifications==NotificationMode.Off?"off":notifications==NotificationMode.Thresholds?"thresholds":"all";
                string waitingValue=waiting==WaitingNoticeMode.Off?"off":waiting==WaitingNoticeMode.Frequent?"frequent":"standard";
                // Lines this class does not own (e.g. the now_doing_ keys) are kept as they are.
                var text=new System.Text.StringBuilder("theme=" + value + Environment.NewLine+"notifications="+alertValue+Environment.NewLine+"waiting="+waitingValue+Environment.NewLine);
                foreach(string raw in existing.Split('\n')) {
                    string line=raw.TrimEnd('\r');
                    int equals=line.IndexOf('=');
                    string key=equals<0?line.Trim():line.Substring(0,equals).Trim();
                    if(line.Trim().Length==0||key=="theme"||key=="notifications"||key=="waiting")continue;
                    text.Append(line).Append(Environment.NewLine);
                }
                File.WriteAllText(path + ".tmp", text.ToString());
                if (File.Exists(path)) File.Replace(path + ".tmp", path, null);
                else File.Move(path + ".tmp", path);
                return true;
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
            catch (SecurityException) { return false; }
        }
        // The settings window's key: now_doing_hotkey=<value> goes where that line is (the first one when there are several;
        // the others go), at the end when there is none, and the line goes when value is empty. Every other line stays exactly
        // as it is, blank lines, trailing spaces and line endings included. A settings.ini that is not UTF-8 is never rewritten.
        public bool SaveHotkey(string value)
        {
            const string Key = "now_doing_hotkey";
            try
            {
                string existing = "";
                bool bom = false;
                if (File.Exists(path)) {
                    byte[] bytes = File.ReadAllBytes(path);
                    bom = bytes.Length>=3&&bytes[0]==0xEF&&bytes[1]==0xBB&&bytes[2]==0xBF;
                    try { existing=new System.Text.UTF8Encoding(false,true).GetString(bytes,bom?3:0,bytes.Length-(bom?3:0)); }
                    catch (System.Text.DecoderFallbackException) { return false; }
                }
                bool keep=!string.IsNullOrWhiteSpace(value);
                string line=Key+"="+(keep?value.Trim():"");
                string newline=existing.Contains("\r\n")?"\r\n":existing.Contains("\n")?"\n":"\r\n";
                var text=new System.Text.StringBuilder();
                bool written=false;
                string[] parts=existing.Split('\n');
                for(int i=0;i<parts.Length;i++) {
                    string raw=parts[i];
                    bool carriage=raw.EndsWith("\r",StringComparison.Ordinal);
                    string content=carriage?raw.Substring(0,raw.Length-1):raw;
                    // The part after the last \n has no line ending of its own (it is empty when the file ends with one).
                    string ending=i==parts.Length-1?(carriage?"\r":""):(carriage?"\r\n":"\n");
                    int equals=content.IndexOf('=');
                    if(equals>0&&content.Substring(0,equals).Trim()==Key) {
                        if(keep&&!written){text.Append(line).Append(ending);written=true;}
                        continue;
                    }
                    text.Append(content).Append(ending);
                }
                if(keep&&!written) {
                    if(text.Length>0&&text[text.Length-1]!='\n')text.Append(newline);
                    text.Append(line).Append(newline);
                }
                File.WriteAllText(path + ".tmp", text.ToString(), new System.Text.UTF8Encoding(bom));
                if (File.Exists(path)) File.Replace(path + ".tmp", path, null);
                else File.Move(path + ".tmp", path);
                return true;
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
            catch (SecurityException) { return false; }
        }
    }

    internal sealed class ThemePalette
    {
        public bool IsDark;
        public Color Surface, Ink, Muted, Border, Separator, Track, Fill, Red, Blue, Warning, Hover, IconBackground, ClaudeBackground, ClaudeInk;
        public static readonly ThemePalette Light = new ThemePalette {
            Surface = Color.White, Ink = Color.FromArgb(35,39,46), Muted = Color.FromArgb(100,107,120),
            Border = Color.FromArgb(219,222,228), Separator = Color.FromArgb(237,238,241),
            Track = Color.FromArgb(235,237,241), Fill = Color.FromArgb(108,117,132),
            Red = Color.FromArgb(209,42,59), Blue = Color.FromArgb(55,111,210), Warning = Color.FromArgb(143,94,53),
            Hover = Color.FromArgb(240,242,246), IconBackground = Color.FromArgb(239,241,244),
            ClaudeBackground = Color.FromArgb(251,237,230), ClaudeInk = Color.FromArgb(196,109,80)
        };
        public static readonly ThemePalette Dark = new ThemePalette {
            IsDark = true, Surface = Color.FromArgb(32,34,39), Ink = Color.FromArgb(240,242,247), Muted = Color.FromArgb(173,181,195),
            Border = Color.FromArgb(71,75,86), Separator = Color.FromArgb(53,57,65),
            Track = Color.FromArgb(60,65,76), Fill = Color.FromArgb(166,178,198),
            Red = Color.FromArgb(255,113,128), Blue = Color.FromArgb(129,178,255), Warning = Color.FromArgb(236,185,131),
            Hover = Color.FromArgb(53,58,68), IconBackground = Color.FromArgb(54,59,69),
            ClaudeBackground = Color.FromArgb(68,48,43), ClaudeInk = Color.FromArgb(237,164,133)
        };
        public static ThemePalette Select(ThemeMode mode, bool systemDark)
        { return mode == ThemeMode.Dark || (mode == ThemeMode.System && systemDark) ? Dark : Light; }
        public static ThemePalette Resolve(ThemeMode mode)
        {
            // Respect Windows contrast themes even when a fixed appearance was selected.
            if (SystemInformation.HighContrast)
                return new ThemePalette {
                    IsDark = SystemColors.Window.GetBrightness() < 0.5f,
                    Surface = SystemColors.Window, Ink = SystemColors.WindowText, Muted = SystemColors.WindowText,
                    Border = SystemColors.WindowText, Separator = SystemColors.WindowText, Track = SystemColors.ControlDark,
                    Fill = SystemColors.Highlight, Red = SystemColors.WindowText, Blue = SystemColors.WindowText,
                    Warning = SystemColors.WindowText, Hover = SystemColors.Control, IconBackground = SystemColors.Window,
                    ClaudeBackground = SystemColors.Window, ClaudeInk = SystemColors.WindowText
                };
            bool dark = false;
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", false))
                {
                    object value = key == null ? null : key.GetValue("AppsUseLightTheme");
                    dark = value is int && (int)value == 0;
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (SecurityException) { }
            return Select(mode, dark);
        }
    }

    internal sealed class ThemeMenuRenderer : ToolStripProfessionalRenderer
    {
        readonly ThemePalette palette;
        public ThemeMenuRenderer(ThemePalette palette) { this.palette = palette; RoundedEdges = false; }
        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
        { using (var b = new SolidBrush(palette.Surface)) e.Graphics.FillRectangle(b, e.AffectedBounds); }
        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        { using (var p = new Pen(palette.Border)) e.Graphics.DrawRectangle(p, 0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1); }
        protected override void OnRenderImageMargin(ToolStripRenderEventArgs e) { }
        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        { using (var b = new SolidBrush(e.Item.Selected ? palette.Hover : palette.Surface)) e.Graphics.FillRectangle(b, new Rectangle(Point.Empty, e.Item.Size)); }
        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        { e.TextColor = e.Item.Enabled ? palette.Ink : palette.Muted; base.OnRenderItemText(e); }
        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
        { e.ArrowColor = palette.Ink; base.OnRenderArrow(e); }
        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        { using (var p = new Pen(palette.Separator)) e.Graphics.DrawLine(p, 8, e.Item.Height / 2, e.Item.Width - 8, e.Item.Height / 2); }
        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            Rectangle r = e.ImageRectangle;
            using (var p = new Pen(palette.Blue, Math.Max(1.5f, r.Height / 8f)))
                e.Graphics.DrawLines(p, new[] { new PointF(r.Left + r.Width * .2f, r.Top + r.Height * .5f), new PointF(r.Left + r.Width * .43f, r.Top + r.Height * .73f), new PointF(r.Left + r.Width * .85f, r.Top + r.Height * .25f) });
        }
    }
}
