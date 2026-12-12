using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace AIUsageManager
{
    internal sealed class UsageRow : Control
    {
        ThemePalette palette=ThemePalette.Light;
        ServiceUsage usage;
        readonly Button login = new Button { Text="ログイン", FlatStyle=FlatStyle.Flat, Cursor=Cursors.Hand, Visible=false };
        public event Action<string> LoginRequested;
        // The text shown when pointing at the row: each box's title on its own line, then its full text.
        public string TipText { get; private set; }
        public ServiceUsage Usage
        {
            get { return usage; }
            set
            {
                usage=value;
                login.Visible=ShowsLogin(value);
                login.AccessibleName=value.Name+" にログイン";
                AccessibleName=value.Name+" "+value.Plan+" "+string.Join("、",value.Windows.Select(w=>w.Label+" "+UsageText.Percent(w.Percent)+" "+UsageText.Reset(w,DateTimeOffset.Now)));
                var alerts=UsageAlerts.ForDisplay(value,DateTimeOffset.Now);
                AccessibleDescription=Stamp(value)+" "+value.Status+" "+value.PlanNote+" "+string.Join("。",alerts.Select(a=>a.Title+"。"+a.Detail));
                TipText=string.Join("\n",new[]{AccessibleName,Stamp(value),value.Status,value.PlanNote}.Concat(alerts.SelectMany(a=>new[]{a.Title,a.Detail})).Where(t=>!string.IsNullOrEmpty(t)));
                Invalidate();
            }
        }
        // Each service's official CLI handles its own login (Claude: claude auth login, Codex: codex login, Grok: grok login).
        internal static bool ShowsLogin(ServiceUsage value) { return value.NeedsLogin&&(value.Name=="Claude"||value.Name=="Codex"||value.Name=="Grok"); }
        // Full names fit two columns; with three or more windows the short names (5h, 週, Fable) are used.
        internal static string Caption(UsageWindow window,int count) { return window.Group!=null?window.SpanLabel:count>=3?window.ShortLabel:window.Label; }
        // A service with limits for groups of models (Antigravity) has one line per group; each line after the first adds this height.
        const int GroupLine=44;
        internal static int GroupExtra(ServiceUsage value) { return Math.Max(0,value.Windows.Select(w=>w.Group).Distinct().Count()-1)*GroupLine; }
        // Four columns are too narrow for "リセットまで 2日 3時間"; use the short form there.
        internal static string ResetText(UsageWindow window,int count,DateTimeOffset now) { return count>=4?UsageText.CompactReset(window,now):UsageText.Reset(window,now); }
        public UsageRow() {
            DoubleBuffered=true;BackColor=Color.White;AccessibleRole=AccessibleRole.Grouping;TabStop=false;
            login.FlatAppearance.BorderSize=0;Controls.Add(login);
            login.Click+=(s,e)=>{if(usage!=null&&LoginRequested!=null)LoginRequested(usage.Name);};
        }
        public void SetLoginBusy(bool busy) { login.Enabled=!busy;login.Text=busy?"ログイン中":"ログイン"; }
        protected override void OnResize(EventArgs e) {
            base.OnResize(e);float scale=Width/388f;
            login.SetBounds((int)(294*scale),(int)(101*scale),(int)(91*scale),(int)(27*scale));
            var old=login.Font;login.Font=new Font("Yu Gothic UI",9*scale);if(old!=Control.DefaultFont)old.Dispose();
        }
        public void ApplyTheme(ThemePalette value) { palette=value;BackColor=value.Surface;ForeColor=value.Ink;login.BackColor=value.Surface;login.ForeColor=value.Blue;login.FlatAppearance.MouseOverBackColor=value.Hover;Invalidate(); }
        static string Stamp(ServiceUsage value)
        { return value.RecordedAt.HasValue ? "取得 "+value.RecordedAt.Value.ToLocalTime().ToString("MM/dd HH:mm:ss") : (value.HasData ? "取得時刻不明" : "取得時刻 —"); }
        static string Shown(UsageAlert alert) { return string.IsNullOrEmpty(alert.Brief)?alert.Detail:alert.Brief; }
        internal static int AlertHeight(UsageAlert alert)
        {
            using(var bitmap=new Bitmap(1,1))using(var g=Graphics.FromImage(bitmap))
            using(var font=new Font("Yu Gothic UI",10,FontStyle.Regular,GraphicsUnit.Pixel))
                return Math.Max(62,(int)Math.Ceiling(g.MeasureString(Shown(alert),font,329).Height)+35);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);if(usage==null)return;
            var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            float scale=Width/388f;g.ScaleTransform(scale,scale);
            Artwork.Provider(g,usage.Name,0,14,palette);
            float nameWidth;
            using(var font=Artwork.Font(14,true))nameWidth=Math.Max(60,(float)Math.Ceiling(g.MeasureString(usage.Name,font).Width));
            Artwork.Text(g,usage.Name,14,true,palette.Ink,new RectangleF(39,11,nameWidth,23),false);
            Artwork.Text(g,usage.Plan+(string.IsNullOrEmpty(usage.PlanNote)?"":" *"),11,false,palette.Muted,new RectangleF(44+nameWidth,12,220-nameWidth,23),false);
            bool online=usage.Source=="オンライン";
            using(var b=new SolidBrush(online?palette.Blue:palette.Muted))g.FillEllipse(b,302,21,5,5);
            Artwork.Text(g,string.IsNullOrEmpty(usage.Source)?"未取得":usage.Source,10,false,palette.Muted,new RectangleF(310,14,78,19),false);
            // The number of windows depends on the plan (e.g. Claude Max: 5時間, 週, 週（Fable）).
            if(usage.Windows.Count==0)Artwork.Text(g,"未取得",11,false,palette.Muted,new RectangleF(39,41,120,20),false);
            float top=0;
            foreach(var group in usage.Windows.GroupBy(w=>w.Group))
            {
                var line=group.ToArray();float start=39;
                if(group.Key!=null){Artwork.Text(g,group.Key,11,false,palette.Ink,new RectangleF(39,41+top,78,20),false);start=117;}
                float column=(387-start)/line.Length;
                for(int i=0;i<line.Length;i++)PaintWindow(g,line[i],line.Length,start+i*column,column,top);
                top+=GroupLine;
            }
            int extra=GroupExtra(usage);
            string stamp=Stamp(usage);
            bool old=usage.RecordedAt.HasValue && DateTimeOffset.Now-usage.RecordedAt.Value>TimeSpan.FromMinutes(15);
            if(old)stamp+="  ·  保存された値";
            Artwork.Text(g,stamp,10,false,palette.Muted,new RectangleF(39,87+extra,349,18),false);
            if(!string.IsNullOrEmpty(usage.Status))Artwork.Text(g,usage.Status,10,false,palette.Warning,new RectangleF(39,105+extra,usage.NeedsLogin?253:349,18),false);
            float warningTop=(string.IsNullOrEmpty(usage.Status)?110:128)+extra;
            foreach(var alert in UsageAlerts.ForDisplay(usage,DateTimeOffset.Now)) {
                Color ink=alert.Informational?palette.Blue:alert.Threshold>=95?palette.Red:palette.Warning;
                int height=AlertHeight(alert);
                using(var background=new SolidBrush(Color.FromArgb(20,ink)))g.FillRectangle(background,39,warningTop,349,height);
                using(var edge=new SolidBrush(ink))g.FillRectangle(edge,39,warningTop,3,height);
                Artwork.Text(g,alert.Title,12,true,ink,new RectangleF(49,warningTop+6,331,20),false);
                using(var font=new Font("Yu Gothic UI",10,FontStyle.Regular,GraphicsUnit.Pixel))
                using(var brush=new SolidBrush(palette.Ink))
                using(var format=new StringFormat {Trimming=StringTrimming.EllipsisCharacter})
                    g.DrawString(Shown(alert),font,brush,new RectangleF(49,warningTop+27,329,height-30),format);
                warningTop+=height+6;
            }
            using(var pen=new Pen(palette.Separator))g.DrawLine(pen,39,Height/scale-1,388,Height/scale-1);
        }
        void PaintWindow(Graphics g,UsageWindow w,int count,float left,float column,float top)
        {
            bool expired=w.ResetsAt.HasValue && w.ResetsAt.Value<=DateTimeOffset.Now;
            Color fill=w.Percent>=80?palette.Red:palette.Fill;
            string caption=Caption(w,count);
            float labelWidth=caption.Length<=3?(count==1?25:35):(count>=3?42:Math.Min(column-90,10+caption.Length*9));
            Artwork.Text(g,caption,11,false,palette.Muted,new RectangleF(left,41+top,labelWidth,20),false);
            Artwork.Text(g,UsageText.Percent(w.Percent),12,true,w.Percent.HasValue?fill:palette.Muted,new RectangleF(left+column-60,40+top,51,20),true);
            // A bar shorter than 12 px only looks like a dot; the percentage alone is clearer then.
            float barLeft=left+labelWidth+1,barWidth=column-labelWidth-59;bool bar=barWidth>=12;
            if(bar&&w.Percent.HasValue)Artwork.Pill(g,palette.Track,new RectangleF(barLeft,49+top,barWidth,5));
            if(bar&&w.Percent.HasValue && w.Percent>0)Artwork.Pill(g,fill,new RectangleF(barLeft,49+top,(float)(barWidth*Math.Min(100,w.Percent.Value)/100),5));
            if(bar&&!w.Percent.HasValue)Artwork.Text(g,"—",10,false,palette.Muted,new RectangleF(barLeft,41+top,barWidth,18),false);
            Artwork.Text(g,ResetText(w,count,DateTimeOffset.Now),10,false,expired?palette.Red:palette.Muted,new RectangleF(left,63+top,column-6,18),false);
        }
    }
    public sealed class PopupForm : Form
    {
        UsageRow[] rows=new UsageRow[0];
        readonly Button refresh=new Button(),close=new Button();
        readonly Panel content=new Panel {AutoScroll=true,TabStop=true,AccessibleName="サービスごとの使用量と警告"};
        readonly ToolTip tips=new ToolTip();
        readonly Icon windowIcon=Artwork.TrayIcon();
        ThemePalette palette=ThemePalette.Light;
        float scale=1;
        bool busy;
        public DateTimeOffset LastDeactivated { get; private set; }
        DateTimeOffset? nextRefresh;
        public event EventHandler RefreshRequested;
        public event Action<string> LoginRequested;
        public PopupForm()
        {
            Text="AI Usage Manager";Icon=windowIcon;FormBorderStyle=FormBorderStyle.None;ShowInTaskbar=false;TopMost=true;StartPosition=FormStartPosition.Manual;
            // Dragging moves the window, so a double click there must not maximize it.
            MaximizeBox=false;MinimizeBox=false;
            AutoScaleMode=AutoScaleMode.None;BackColor=Color.White;DoubleBuffered=true;KeyPreview=true;
            AccessibleName="AI 使用量";
            Controls.Add(content);
            ConfigureButton(refresh,"更新", "使用量を更新 (F5)");ConfigureButton(close,"×","閉じる (Esc)");
            tips.OwnerDraw=true;
            tips.Draw+=(s,e)=> {
                using(var b=new SolidBrush(palette.Surface))e.Graphics.FillRectangle(b,e.Bounds);
                using(var p=new Pen(palette.Border))e.Graphics.DrawRectangle(p,e.Bounds.X,e.Bounds.Y,e.Bounds.Width-1,e.Bounds.Height-1);
                var bounds=Rectangle.Inflate(e.Bounds,-4,-2);
                TextRenderer.DrawText(e.Graphics,e.ToolTipText,e.Font,bounds,palette.Ink,TextFormatFlags.NoPrefix|TextFormatFlags.Left|TextFormatFlags.VerticalCenter);
            };
            refresh.Click+=(s,e)=>{if(RefreshRequested!=null)RefreshRequested(this,EventArgs.Empty);};
            close.Click+=(s,e)=>Hide();
            Deactivate+=(s,e)=>{LastDeactivated=DateTimeOffset.UtcNow;Hide();};
            KeyDown+=(s,e)=>{if(e.KeyCode==Keys.Escape){Hide();e.Handled=true;}if(e.KeyCode==Keys.F5){if(!busy&&RefreshRequested!=null)RefreshRequested(this,EventArgs.Empty);e.Handled=true;}};
            SetUsage(new[]{ServiceUsage.Empty("Claude",""),ServiceUsage.Empty("Codex",""),ServiceUsage.Empty("Grok","")});
            SetTheme(ThemeMode.System);
        }
        void ConfigureButton(Button button,string text,string label)
        {
            button.Text=text;button.FlatStyle=FlatStyle.Flat;button.FlatAppearance.BorderSize=0;
            button.Cursor=Cursors.Hand;button.AccessibleName=label;tips.SetToolTip(button,label);Controls.Add(button);
        }
        public void SetTheme(ThemeMode mode) { ApplyTheme(ThemePalette.Resolve(mode)); }
        internal void ApplyTheme(ThemePalette value)
        {
            palette=value;BackColor=value.Surface;ForeColor=value.Ink;
            content.BackColor=value.Surface;content.ForeColor=value.Ink;
            foreach(var row in rows)row.ApplyTheme(value);
            foreach(var button in new[]{refresh,close}) {
                button.BackColor=value.Surface;button.ForeColor=value.Muted;
                button.FlatAppearance.MouseOverBackColor=value.Hover;button.FlatAppearance.MouseDownBackColor=value.Track;
            }
            tips.BackColor=value.Surface;tips.ForeColor=value.Ink;
            if(IsHandleCreated)ApplyWindowTheme();
            Invalidate(true);
        }
        void ApplyWindowTheme() { int dark=palette.IsDark?1:0;DwmSetWindowAttribute(Handle,20,ref dark,4); }
        // One row per service: Claude, Codex and Grok, and Antigravity when its CLI is installed.
        void FitRows(int count)
        {
            if(count==rows.Length)return;
            var kept=rows.Take(count).ToList();
            foreach(var row in rows.Skip(count)){tips.SetToolTip(row,null);content.Controls.Remove(row);row.Dispose();}
            while(kept.Count<count) {
                var row=new UsageRow();row.ApplyTheme(palette);row.LoginRequested+=name=>{if(LoginRequested!=null)LoginRequested(name);};
                content.Controls.Add(row);kept.Add(row);
            }
            rows=kept.ToArray();
        }
        public void SetUsage(ServiceUsage[] values)
        {
            FitRows(values.Length);
            for(int i=0;i<rows.Length;i++) { rows[i].Usage=values[i];tips.SetToolTip(rows[i],rows[i].TipText); }
            LayoutRows();Invalidate();if(Visible)ClampToScreen();
        }
        public void SetRefresh(bool isBusy,DateTimeOffset? next)
        {busy=isBusy;nextRefresh=next;refresh.Enabled=!busy;refresh.Text=busy?"更新中":"更新";Invalidate();}
        public void SetLoginBusy(bool value) { foreach(var row in rows)row.SetLoginBusy(value); }
        StatusSummary status;
        // The line under the heading shows AIの状況 (outage, partial outage, recent reset or normal).
        public void SetStatus(StatusSummary value) { status=value;AccessibleDescription=value==null?null:value.Line;Invalidate(); }
        public void TickDisplay() { if(Visible){SetUsage(rows.Select(row=>row.Usage).ToArray());} }
        // The waiting list under the heading: waits oldest first, then finished items; at most four lines and 「ほか N件」.
        const int WaitingLines=4;
        WaitingList waiting=new WaitingList();
        DateTimeOffset waitingNow=DateTimeOffset.Now;
        readonly List<KeyValuePair<RectangleF,string>> waitingTargets=new List<KeyValuePair<RectangleF,string>>();
        public event Action<string> WaitingOpenRequested;
        public void SetWaiting(WaitingList list,DateTimeOffset now) { waiting=list??new WaitingList();waitingNow=now;LayoutRows();Invalidate();if(Visible)ClampToScreen(); }
        WaitingItem[] WaitingShown() { return waiting.Items.Take(WaitingLines).ToArray(); }
        int WaitingHeight()
        {
            int lines=WaitingShown().Length+waiting.Unreadable.Length;
            return lines==0?0:26+WaitingShown().Length*22+(waiting.Items.Length>WaitingLines?20:0)+waiting.Unreadable.Length*20+6;
        }
        internal static string Elapsed(DateTimeOffset since,DateTimeOffset now)
        { int minutes=Math.Max(0,(int)Math.Floor((now-since).TotalMinutes));return minutes<60?minutes+"分":minutes/60+"時間"+minutes%60+"分"; }
        // Never 「対応待ちなし」 unless every record was read.
        internal static string WaitingHeading(WaitingList list)
        {
            int waits=list.Items.Count(i=>i.Reason!=WaitReason.Finished);
            return waits>0?"対応待ち "+waits+"件":list.Unreadable.Length>0?"対応待ちを確認できません":"対応待ちなし";
        }
        static string ReasonText(WaitReason reason) { return reason==WaitReason.Question?"質問":reason==WaitReason.Confirm?"確認":"完了"; }
        internal string WaitingText
        {
            get { return string.Join("\n",WaitingShown().Select(i=>i.Service+" "+(string.IsNullOrEmpty(i.Place)?"":i.Place+" ")+ReasonText(i.Reason)+" "+Elapsed(i.Since,waitingNow))
                .Concat(waiting.Unreadable.Select(u=>u.Service+"の"+u.Reason))); }
        }
        string WaitingTarget(Point location)
        {
            var point=new PointF(location.X/scale,location.Y/scale);
            foreach(var target in waitingTargets)if(target.Key.Contains(point))return target.Value;
            return null;
        }
        protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e);Cursor=WaitingTarget(e.Location)!=null?Cursors.Hand:Cursors.Default; }
        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);string app=WaitingTarget(e.Location);
            if(app!=null&&e.Button==MouseButtons.Left&&WaitingOpenRequested!=null)WaitingOpenRequested(app);
        }
        void PaintWaiting(Graphics g)
        {
            waitingTargets.Clear();
            if(WaitingHeight()==0)return;
            int waits=waiting.Items.Count(i=>i.Reason!=WaitReason.Finished);float y=66;
            Artwork.Text(g,WaitingHeading(waiting),11,true,waits>0?palette.Warning:palette.Muted,new RectangleF(20,y,240,22),false);y+=26;
            foreach(var item in WaitingShown()) {
                bool done=item.Reason==WaitReason.Finished;
                Artwork.Text(g,item.Service,10,true,palette.Ink,new RectangleF(20,y,64,20),false);
                Artwork.Text(g,item.Place??"",10,false,palette.Muted,new RectangleF(86,y,190,20),false);
                Artwork.Text(g,ReasonText(item.Reason),10,!done,done?palette.Muted:palette.Warning,new RectangleF(280,y,44,20),false);
                Artwork.Text(g,Elapsed(item.Since,waitingNow),10,false,palette.Ink,new RectangleF(324,y,76,20),true);
                if(AppLinks.For(item.App)!=null)waitingTargets.Add(new KeyValuePair<RectangleF,string>(new RectangleF(16,y-1,388,22),item.App));
                y+=22;
            }
            if(waiting.Items.Length>WaitingLines){Artwork.Text(g,"ほか "+(waiting.Items.Length-WaitingLines)+"件",10,false,palette.Muted,new RectangleF(20,y,200,18),false);y+=20;}
            foreach(var unreadable in waiting.Unreadable){Artwork.Text(g,unreadable.Service+"の"+unreadable.Reason,10,false,palette.Muted,new RectangleF(20,y,380,18),false);y+=20;}
        }
        void LayoutRows() { LayoutRows(Screen.FromControl(this).WorkingArea); }
        void LayoutRows(Rectangle area)
        {
            var heights=rows.Select(row=>(string.IsNullOrEmpty(row.Usage.Status)?116:134)+UsageRow.GroupExtra(row.Usage)+UsageAlerts.ForDisplay(row.Usage,DateTimeOffset.Now).Sum(a=>UsageRow.AlertHeight(a)+6)).ToArray();
            int total=heights.Sum(height=>P(height)),extra=P(WaitingHeight());
            int available=Math.Max(P(80),area.Height-P(16)-P(112)-extra);
            int viewport=Math.Min(total,available),y=0,scroll=-content.AutoScrollPosition.Y;
            content.SuspendLayout();content.AutoScrollPosition=Point.Empty;
            ClientSize=new Size(P(420),P(112)+extra+viewport);
            content.SetBounds(P(16),P(68)+extra,P(388),viewport);
            int rowWidth=P(388)-(total>viewport?SystemInformation.VerticalScrollBarWidth:0);
            for(int i=0;i<rows.Length;i++) { int height=P(heights[i]);rows[i].SetBounds(0,y,rowWidth,height);y+=height; }
            content.AutoScrollMinSize=new Size(0,total);content.ResumeLayout();
            content.AutoScrollPosition=new Point(0,Math.Min(scroll,Math.Max(0,total-viewport)));
            refresh.SetBounds(P(302),P(17),P(66),P(32));close.SetBounds(P(373),P(17),P(28),P(32));
            var old=refresh.Font;refresh.Font=new Font("Yu Gothic UI",9*scale);if(old!=Control.DefaultFont)old.Dispose();
            old=close.Font;close.Font=new Font("Segoe UI",14*scale);if(old!=Control.DefaultFont)old.Dispose();
        }
        int P(float n) { return (int)Math.Round(n*scale); }
        public void OpenAt(Point anchor)
        {
            var monitor=MonitorFromPoint(anchor,2);uint x,y;
            try { if(GetDpiForMonitor(monitor,0,out x,out y)==0)scale=x/96f; }catch(DllNotFoundException){}catch(EntryPointNotFoundException){}
            var area=Screen.FromPoint(anchor).WorkingArea;
            scale=Math.Min(scale,(area.Width-16)/420f);LayoutRows(area);
            Location=new Point(Math.Max(area.Left+P(8),Math.Min(anchor.X-Width/2,area.Right-Width-P(8))),Math.Max(area.Top+P(8),Math.Min(anchor.Y-Height-P(10),area.Bottom-Height-P(8))));
            Show();Activate();refresh.Focus();
        }
        void ClampToScreen()
        {
            var area=Screen.FromControl(this).WorkingArea;
            Location=new Point(Math.Max(area.Left,Math.Min(Left,area.Right-Width)),Math.Max(area.Top,Math.Min(Top,area.Bottom-Height)));
        }
        protected override bool ProcessCmdKey(ref Message message,Keys keyData)
        {
            int maximum=content.AutoScrollMinSize.Height-content.ClientSize.Height;
            if(maximum>0) {
                int position=-content.AutoScrollPosition.Y;
                int page=Math.Max(P(40),content.ClientSize.Height-P(24));
                if(keyData==Keys.Home)position=0;
                else if(keyData==Keys.End)position=maximum;
                else if(keyData==Keys.PageDown)position+=page;
                else if(keyData==Keys.PageUp)position-=page;
                else return base.ProcessCmdKey(ref message,keyData);
                content.AutoScrollPosition=new Point(0,Math.Max(0,Math.Min(position,maximum)));return true;
            }
            return base.ProcessCmdKey(ref message,keyData);
        }
        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if(e.CloseReason==CloseReason.UserClosing){e.Cancel=true;Hide();}
            base.OnFormClosing(e);
        }
        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            if(m.Msg==0x02E0){scale=(m.WParam.ToInt32()&0xffff)/96f;LayoutRows();ClampToScreen();}
            // The window can be moved by dragging any part of it that is not a button, a service row or a waiting item.
            if(m.Msg==0x84&&m.Result==(IntPtr)1) {
                long at=m.LParam.ToInt64();
                if(WaitingTarget(PointToClient(new Point((short)(at&0xffff),(short)((at>>16)&0xffff))))==null)m.Result=(IntPtr)2;
            }
        }
        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);int value=2;DwmSetWindowAttribute(Handle,33,ref value,4);ApplyWindowTheme();
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);var g=e.Graphics;g.ScaleTransform(scale,scale);g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            Artwork.Text(g,"使用量",18,true,palette.Ink,new RectangleF(20,16,150,28),false);
            Color statusInk=status==null?palette.Muted:status.Tone=="critical"?palette.Red:status.Tone=="warning"?palette.Warning:status.Tone=="reset"?palette.Blue:palette.Muted;
            Artwork.Text(g,status==null?"AI Usage Manager":status.Line,10,status!=null&&(status.Tone=="critical"||status.Tone=="warning"),statusInk,new RectangleF(20,44,276,18),false);
            PaintWaiting(g);
            string footer=busy?"使用量を取得しています…":"5分ごとに自動更新";
            if(!busy&&nextRefresh.HasValue)footer+="  ·  次回 "+nextRefresh.Value.ToLocalTime().ToString("HH:mm");
            Artwork.Text(g,footer,10,false,palette.Muted,new RectangleF(20,ClientSize.Height/scale-35,380,26),false);
            using(var pen=new Pen(palette.Border))g.DrawRectangle(pen,0,0,ClientSize.Width/scale-1,ClientSize.Height/scale-1);
        }
        protected override void Dispose(bool disposing){if(disposing)tips.Dispose();base.Dispose(disposing);if(disposing)windowIcon.Dispose();}
        [DllImport("dwmapi.dll")]static extern int DwmSetWindowAttribute(IntPtr hwnd,int attribute,ref int value,int size);
        [DllImport("user32.dll")]static extern IntPtr MonitorFromPoint(Point point,uint flags);
        [DllImport("shcore.dll")]static extern int GetDpiForMonitor(IntPtr monitor,int type,out uint x,out uint y);
    }
}
