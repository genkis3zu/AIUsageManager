using System;
using System.Linq;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using AIUsageManager;
using Microsoft.Win32;

internal static class UiTests
{
    sealed class FakeWaiting : IWaitingSource
    {
        public volatile string Id="s1";
        public DateTimeOffset Since=DateTimeOffset.Now.AddMinutes(-4);
        public WaitingSnapshotInput Read(DateTimeOffset now)
        {
            var session=new ClaudeSession{Pid=1,SessionId=Id,Status="waiting",WaitingFor="input needed",StatusUpdatedAt=Since,Name="Fix login",Entrypoint="claude-desktop"};
            return new WaitingSnapshotInput{Claude=new[]{session},ClaudeReadable=true,Codex=new CodexThread[0],CodexReadable=true};
        }
    }
    sealed class FakeSource : IUsageSource
    {
        public int Calls;
        public bool LastManual;
        TaskCompletionSource<ServiceUsage[]> pending;
        public Task<ServiceUsage[]> FetchAllAsync(CancellationToken cancellation, bool manual)
        { Calls++;LastManual=manual;pending=new TaskCompletionSource<ServiceUsage[]>();return pending.Task; }
        public void Complete()
        { pending.SetResult(new[]{ServiceUsage.Empty("Claude",""),ServiceUsage.Empty("Codex",""),ServiceUsage.Empty("Grok","")}); }
        public void Complete(ServiceUsage[] values) { pending.SetResult(values); }
    }
    sealed class FakeStartup : IStartupStore
    {
        public string Value; public bool Fail;
        public string Read() { return Value; }
        public bool Write(string command) { if(Fail)return false;Value=command;return true; }
        public bool Delete() { if(Fail)return false;Value=null;return true; }
        public bool IsDisabled() { return false; }
        public bool ClearDisabled() { return !Fail; }
    }
    // Stands in for the tray app behind the settings window: it keeps the values, answers Apply with NextOutcome and notes each call.
    sealed class FakeSettingsHost : ISettingsHost
    {
        public SettingsValues Values; public string Problem; public bool CanStart; public ThemePalette Colours;
        public SettingsOutcome NextOutcome=new SettingsOutcome(); public List<string> Calls=new List<string>();
        public SettingsValues Current() { return Values.Copy(); }
        public string HotkeyProblem { get { return Problem; } }
        public bool CanStartAtSignIn { get { return CanStart; } }
        public ThemePalette Palette { get { return Colours; } }
        public SettingsOutcome Apply(SettingsValues wanted) { Calls.Add("Apply");if(NextOutcome.HotkeyProblem==null)Values=wanted.Copy();return NextOutcome; }
        public void PauseHotkey() { Calls.Add("Pause"); }
        public void ResumeHotkey() { Calls.Add("Resume"); }
    }
    static void CheckSettingsForm()
    {
        var host=new FakeSettingsHost{Values=new SettingsValues{Hotkey="DoubleRightCtrl",Theme=ThemeMode.Dark,Notifications=NotificationMode.All,Waiting=WaitingNoticeMode.Standard},CanStart=true,Colours=ThemePalette.Dark};
        using(var form=new SettingsForm(host))
        {
            form.Show();Application.DoEvents();
            Assert(form.Text=="設定"&&form.KeyBox.Text=="右Ctrl × 2回"&&form.ThemeChoice.Text=="ダーク"&&form.NoticeChoice.Text=="上限・急増・到達予測"&&form.WaitingChoice.Text=="3分後、その後10分ごと"&&form.StartChoice.Visible&&!form.StartChoice.Checked,"The settings window shows the values in use");
            Assert(!form.ApplyButton.Enabled&&form.KeyNote.Text==SettingsForm.KeyHint&&form.BackColor==ThemePalette.Dark.Surface,"Nothing to apply at first, the hint is shown and the colours follow the theme");
            Assert(form.Controls.Cast<Control>().Where(c=>c.Visible).All(c=>form.ClientRectangle.Contains(c.Bounds)),"Every control fits inside the settings window");
            Assert(form.KeyBox.ImeMode==ImeMode.Disable&&form.KeyBox.ReadOnly,"The key box never starts Japanese input");
            // Checked below, after the 適用 check, so that one build shows whether that one fails.
            bool keyWorksAtOpen=!form.Recording&&!form.KeyBox.Focused&&!host.Calls.Contains("Pause");
            form.KeyBox.Focus();Application.DoEvents();
            Assert(form.Recording&&host.Calls.Last()=="Pause","Choosing the key box stops the input window's key");
            // Keys reach the key box as Windows sends them, through the message queue: a key the box cannot record
            // says why, instead of doing nothing.
            PostKey(form.KeyBox,0x4E,0x31,false);
            Assert(form.KeyNote.Text=="「N」は使えません。Ctrl・Alt・Shift のうち2つ以上と、英字・数字・F1〜F24・Space を一緒に押します。"&&form.KeyNote.ForeColor==ThemePalette.Dark.Warning&&form.KeyBox.Text=="右Ctrl × 2回","A key the key box cannot record says why");
            PostKey(form.KeyBox,0x11,0x1D,true);
            Assert(form.KeyNote.Text=="「右Ctrl × 2回」は、欄の右の ▲▼ で選びます。","Right Ctrl pressed on its own points to ▲▼");
            PostKeyMessage(form.KeyBox,0x100,0x11,0x1D,false);PostKey(form.KeyBox,0x4E,0x31,false);PostKeyMessage(form.KeyBox,0x101,0x11,0x1D,false);Application.DoEvents();
            Assert(form.KeyNote.Text.StartsWith("「N」は使えません。"),"Ctrl let go after another key does not point to ▲▼");
            PostKey(form.KeyBox,0x08,0x0E,false);
            Assert(form.KeyNote.Text=="キーをなしにするときは「クリア」を押します。","Backspace points to クリア");
            Assert(SettingsForm.KeyHint.Contains("2回押しは、欄の右の ▲▼ で選びます。"),"The hint says double presses are chosen with ▲▼");
            Assert(TextRenderer.MeasureText(SettingsForm.KeyHint,form.KeyNote.Font,new Size(form.KeyNote.Width,10000),TextFormatFlags.WordBreak).Height<=form.KeyNote.Height,"The hint fits under the key box");
            Assert(form.RecordKey(Keys.Control|Keys.V,false)&&form.KeyBox.Text=="右Ctrl × 2回"&&form.KeyNote.Text.StartsWith("「Ctrl+V」は使えません。"),"Ctrl+V is not recorded, and the box says why");
            Assert(form.RecordKey(Keys.Alt|Keys.A,false)&&host.Calls.Count(c=>c=="Apply")==0,"Alt+A in the key box does not press 適用");
            Assert(!form.RecordKey(Keys.Tab,false)&&!form.RecordKey(Keys.Escape,false)&&!form.RecordKey(Keys.Enter,false)&&!form.RecordKey(Keys.Alt|Keys.F4,false),"Tab, Esc, Enter and Alt+F4 keep their usual meaning");
            Assert(form.RecordKey(Keys.Control|Keys.Alt|Keys.N,false)&&form.KeyBox.Text=="Ctrl+Alt+N"&&form.Chosen.Hotkey=="Ctrl+Alt+N"&&form.ApplyButton.Enabled&&form.KeyNote.Text==SettingsForm.KeyHint,"Pressing a combination records it and puts the hint back");
            form.ApplyButton.PerformClick();Application.DoEvents();
            Assert(host.Values.Hotkey=="Ctrl+Alt+N"&&!form.ApplyButton.Enabled&&host.Calls.SkipWhile(c=>c!="Apply").Skip(1).LastOrDefault()=="Pause"&&form.Recording,"Applying while the key box is chosen keeps the key stopped afterwards");
            form.ThemeChoice.Focus();Application.DoEvents();
            Assert(!form.Recording&&host.Calls.Last()=="Resume","Leaving the key box gives the key back");
            // A mouse click gives 適用 the focus; 適用 is then turned off, and the focus must not move into the key box.
            form.ThemeChoice.SelectedIndex=0;form.ApplyButton.Focus();form.ApplyButton.PerformClick();Application.DoEvents();
            Assert(!form.Recording&&!form.KeyBox.Focused&&host.Calls.Last()=="Apply","Pressing 適用 with the mouse leaves the input window's key working");
            Assert(keyWorksAtOpen,"Opening the settings window does not stop the input window's key");
            form.DownButton.PerformClick();Assert(form.Chosen.Hotkey=="DoubleCtrl"&&form.KeyBox.Text=="Ctrl × 2回","▼ chooses the first double press");
            form.UpButton.PerformClick();Assert(form.Chosen.Hotkey=="DoubleRightAlt","▲ goes back round");
            form.ClearButton.PerformClick();Assert(form.Chosen.Hotkey==null&&form.KeyBox.Text=="なし","クリア chooses no key");
            host.NextOutcome=new SettingsOutcome{HotkeyProblem="ショートカット「Ctrl+Alt+M」は、ほかのアプリが使っているため使えません"};
            form.RecordKey(Keys.Control|Keys.Alt|Keys.M,false);form.ApplyButton.PerformClick();
            Assert(form.KeyNote.Text==host.NextOutcome.HotkeyProblem&&form.KeyNote.ForeColor==ThemePalette.Dark.Red&&form.KeyBox.Text=="Ctrl+Alt+N","A key that cannot be used is not kept and the reason is shown");
            host.NextOutcome=new SettingsOutcome{SaveProblem=SettingsForm.SaveFailed};
            form.ThemeChoice.SelectedIndex=1;host.Colours=ThemePalette.Light;form.OkButton.PerformClick();Application.DoEvents();
            Assert(form.Visible&&form.Status.Text==SettingsForm.SaveFailed&&form.BackColor==ThemePalette.Light.Surface,"OK keeps the window open when something went wrong, and the colours change at once");
            host.NextOutcome=new SettingsOutcome();form.WaitingChoice.SelectedIndex=2;form.OkButton.PerformClick();Application.DoEvents();
            Assert(!form.Visible&&host.Values.Waiting==WaitingNoticeMode.Off,"OK applies and closes");
        }
        var broken=new FakeSettingsHost{Values=new SettingsValues{Hotkey="Shift+N"},Problem="settings.ini の now_doing_hotkey「Shift+N」の書き方が違います（例: Ctrl+Alt+N、DoubleCtrl）",CanStart=false,Colours=ThemePalette.Light};
        using(var form=new SettingsForm(broken))
        {
            form.Show();Application.DoEvents();
            Assert(form.KeyBox.Text=="Shift+N"&&form.KeyNote.Text==broken.Problem&&form.ApplyButton.Enabled&&!form.StartChoice.Visible,"A key that is not working shows why, and can be applied again as it is");
            form.ThemeChoice.SelectedIndex=2;form.CancelChoice.PerformClick();Application.DoEvents();
            Assert(!form.Visible&&broken.Calls.Count(c=>c=="Apply")==0,"キャンセル closes without applying");
        }
    }
    sealed class FakeLogin : ILoginLauncher
    {
        public int Calls;
        public string Service;
        public readonly TaskCompletionSource<string> Pending=new TaskCompletionSource<string>();
        public Task<string> LoginAsync(string service) { Calls++;Service=service;return Pending.Task; }
    }
    static T Field<T>(object o,string name) { return (T)o.GetType().GetField(name,BindingFlags.Instance|BindingFlags.NonPublic).GetValue(o); }
    // Opens the settings window from the tray menu, as a person would.
    static SettingsForm OpenSettings(TrayContext context)
    {
        Field<ContextMenuStrip>(context,"menu").Items.Cast<ToolStripItem>().First(i=>i.Text=="設定…").PerformClick();Application.DoEvents();
        return Field<SettingsForm>(context,"settingsWindow");
    }
    sealed class SettingsResultForTest { public string Status; public bool StartChecked; }
    // Changes settings in the settings window, presses 適用 and closes the window: left open, it would change which window
    // comes to the front in the checks that follow.
    static SettingsResultForTest ApplySettings(TrayContext context,Action<SettingsValues> change)
    {
        var form=OpenSettings(context);var values=form.Chosen;change(values);form.Choose(values);form.ApplyButton.PerformClick();Application.DoEvents();
        var result=new SettingsResultForTest{Status=form.Status.Text,StartChecked=form.StartChoice.Checked};
        form.Close();Application.DoEvents();
        return result;
    }
    static int passed;
    static void Assert(bool value,string name) { if(!value)throw new Exception(name);passed++;Console.WriteLine("PASS "+name); }
    static bool Pump(Func<bool> done)
    {
        var until=DateTime.UtcNow.AddSeconds(3);
        while(!done()&&DateTime.UtcNow<until){Application.DoEvents();Thread.Sleep(5);}return done();
    }
    static void CheckSettings(ThemeSettings settings,string path)
    {
        Assert(settings.Load()==ThemeMode.System,"Missing preference follows Windows");
        Assert(settings.LoadNotifications()==NotificationMode.All,"Usage warnings default to all notification types");
        Assert(settings.SaveNotifications(NotificationMode.Off)&&settings.Load()==ThemeMode.System,"Muting notifications preserves theme");
        File.WriteAllText(path,"invalid setting");
        Assert(settings.Load()==ThemeMode.System,"Malformed preference follows Windows");
        foreach(var mode in new[]{ThemeMode.Light,ThemeMode.System,ThemeMode.Dark})
            Assert(settings.Save(mode)&&new ThemeSettings(path).Load()==mode,"Preference persists "+mode);
        Assert(settings.SaveNotifications(NotificationMode.Thresholds)&&settings.Save(ThemeMode.Dark)&&new ThemeSettings(path).LoadNotifications()==NotificationMode.Thresholds,"Theme changes retain persisted notification mode");
        settings.SaveNotifications(NotificationMode.All);
        Assert(!new ThemeSettings(Path.Combine(path,"settings.ini")).Save(ThemeMode.Dark),"Unwritable preference returns failure without throwing");
        Assert(ThemePalette.Select(ThemeMode.System,true).IsDark&&!ThemePalette.Select(ThemeMode.System,false).IsDark,"Automatic palette follows both Windows appearances");
        Assert(ThemePalette.Select(ThemeMode.Dark,false).IsDark&&!ThemePalette.Select(ThemeMode.Light,true).IsDark,"Explicit palette overrides Windows appearance");
    }
    static void CaptureMenu(ContextMenuStrip menu,ToolStripMenuItem themes)
    {
        string output=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"screenshots");Directory.CreateDirectory(output);
        menu.Show(new Point(30,30));themes.ShowDropDown();Application.DoEvents();
        using(var image=new Bitmap(menu.Width,menu.Height)) {
            menu.DrawToBitmap(image,new Rectangle(Point.Empty,image.Size));image.Save(Path.Combine(output,"menu-dark.png"),ImageFormat.Png);
        }
        using(var image=new Bitmap(themes.DropDown.Width,themes.DropDown.Height)) {
            themes.DropDown.DrawToBitmap(image,new Rectangle(Point.Empty,image.Size));image.Save(Path.Combine(output,"theme-menu-dark.png"),ImageFormat.Png);
        }
        themes.HideDropDown();menu.Close();
    }
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr hwnd,int message,IntPtr wParam,IntPtr lParam);
    [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool PostMessage(IntPtr hwnd,int message,IntPtr wParam,IntPtr lParam);
    // A key message as Windows puts it in the queue: lParam holds the repeat count 1, the scan code, the extended-key flag
    // (right Ctrl and right Alt) and, for a key-up (0x101), the "was down" and "going up" flags.
    static void PostKeyMessage(Control target,int message,int key,int scan,bool extended)
    {
        long lParam=1|((long)scan<<16)|(extended?1L<<24:0)|(message==0x101?3L<<30:0);
        PostMessage(target.Handle,message,(IntPtr)key,new IntPtr(unchecked((int)lParam)));
    }
    // A key pressed and let go (0x100 key-down, 0x101 key-up), then handled.
    static void PostKey(Control target,int key,int scan,bool extended)
    { PostKeyMessage(target,0x100,key,scan,extended);PostKeyMessage(target,0x101,key,scan,extended);Application.DoEvents(); }
    static void CheckHotkeyAndDrag()
    {
        var key=NowDoingHotkey.Parse("Ctrl+Alt+Shift+F24");int presses=0;
        using(var first=new HotkeyWindow(key,()=>presses++))
        {
            Assert(first.Registered,"The shortcut key is registered with Windows");
            using(var second=new HotkeyWindow(key,()=>{}))Assert(!second.Registered,"A shortcut key that is already taken is reported as not registered");
            SendMessage(first.Handle,0x0312,(IntPtr)1,IntPtr.Zero);
            Assert(presses==1,"Pressing the shortcut key opens the いまやってること window");
            SendMessage(first.Handle,0x0312,(IntPtr)2,IntPtr.Zero);
            Assert(presses==1,"Another shortcut key message does nothing");
        }
        using(var again=new HotkeyWindow(key,()=>{}))Assert(again.Registered,"Closing gives the shortcut key back to Windows");
        var hook=new DoubleTapHook(DoubleTapKey.RightShift,()=>{});
        Assert(hook.Installed,"The keyboard hook for a double press is installed");
        // Every key on the PC waits for the hook, so it must not wait for the tray's window thread (diary checks, menus).
        Assert(hook.HookThreadId!=0&&hook.HookThreadId!=GetCurrentThreadId(),"The keyboard hook runs on a thread of its own");
        hook.Dispose();
        Assert(!hook.Installed,"Closing removes the keyboard hook");
        using(var again=new DoubleTapHook(DoubleTapKey.RightShift,()=>{}))Assert(again.Installed,"The keyboard hook can be installed again");
        string hookFixture=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"test-fixtures",Guid.NewGuid().ToString("N"));Directory.CreateDirectory(hookFixture);
        using(var show=new EventWaitHandle(false,EventResetMode.AutoReset))
        {
            var tray=new TrayContext(false,show,new FakeSource(),new ThemeSettings(Path.Combine(hookFixture,"settings.ini")),new FakeLogin(),null,text=>{},null,null,nowDoingHotkey:"DoubleRightShift");
            var tap=Field<DoubleTapHook>(tray,"nowDoingTap");
            Assert(tap!=null&&tap.Installed&&Field<HotkeyWindow>(tray,"nowDoingKey")==null,"now_doing_hotkey=DoubleRightShift installs the keyboard hook instead of registering a shortcut key");
            Assert(tray.HotkeyValue=="DoubleRightShift"&&tray.HotkeyProblem==null,"The tray app knows which key it uses");
            Assert(tray.UseHotkey("Ctrl+Alt+Shift+F24")==null&&Field<DoubleTapHook>(tray,"nowDoingTap")==null&&!tap.Installed&&Field<HotkeyWindow>(tray,"nowDoingKey").Registered,"The tray app swaps the key without a restart");
            using(var held=new HotkeyWindow(NowDoingHotkey.Parse("Ctrl+Alt+Shift+F23"),()=>{}))
                Assert(tray.UseHotkey("Ctrl+Alt+Shift+F23")=="ショートカット「Ctrl+Alt+Shift+F23」は、ほかのアプリが使っているため使えません"&&tray.HotkeyProblem!=null,"A key another app holds is reported");
            tray.UseHotkey("Ctrl+Alt+Shift+F24");tray.PauseHotkey();tray.PauseHotkey();
            using(var free=new HotkeyWindow(NowDoingHotkey.Parse("Ctrl+Alt+Shift+F24"),()=>{}))Assert(free.Registered&&Field<HotkeyWindow>(tray,"nowDoingKey")==null,"Pausing gives the key back to Windows");
            tray.ResumeHotkey();tray.ResumeHotkey();
            Assert(Field<HotkeyWindow>(tray,"nowDoingKey").Registered&&tray.HotkeyProblem==null,"Resuming takes the key again, once");
            Assert(tray.UseHotkey(null)==null&&tray.HotkeyValue==null&&Field<HotkeyWindow>(tray,"nowDoingKey")==null&&Field<DoubleTapHook>(tray,"nowDoingTap")==null,"Choosing no key removes it");
            tray.UseHotkey("DoubleRightShift");tap=Field<DoubleTapHook>(tray,"nowDoingTap");
            tray.ExitThread();
            Assert(!tap.Installed,"The tray app removes the keyboard hook when it exits");
        }
        using(var show=new EventWaitHandle(false,EventResetMode.AutoReset))
        {
            // The settings window drives the tray app: the key, the colours, and exiting while it is open.
            string ini=Path.Combine(hookFixture,"settings-window.ini");
            var tray=new TrayContext(false,show,new FakeSource(),new ThemeSettings(ini),new FakeLogin(),null,text=>{},null,null,nowDoingHotkey:"DoubleRightShift");
            var items=Field<ContextMenuStrip>(tray,"menu").Items.Cast<ToolStripItem>().Select(i=>i.Text).ToArray();
            Assert(items.Contains("設定…")&&!items.Contains("テーマ")&&!items.Contains("通知")&&!items.Contains("対応待ちの通知")&&!items.Contains("Windowsのサインイン時に起動"),"The tray menu has 設定… instead of the four setting items");
            var window=OpenSettings(tray);Assert(OpenSettings(tray)==window&&Application.OpenForms.OfType<SettingsForm>().Count()==1,"Choosing 設定… twice shows one window");
            window.KeyBox.Focus();Application.DoEvents();Assert(Field<DoubleTapHook>(tray,"nowDoingTap")==null,"While the key box is chosen the double press does not open the input window");
            window.RecordKey(Keys.Control|Keys.Alt|Keys.Shift|Keys.F24,false);window.ApplyButton.PerformClick();window.ThemeChoice.Focus();Application.DoEvents();
            Assert(Field<HotkeyWindow>(tray,"nowDoingKey").Registered&&File.ReadAllText(ini).Contains("now_doing_hotkey=Ctrl+Alt+Shift+F24"),"A recorded key works at once and is saved");
            using(new HotkeyWindow(NowDoingHotkey.Parse("Ctrl+Alt+Shift+F22"),()=>{})) {
                window.RecordKey(Keys.Control|Keys.Alt|Keys.Shift|Keys.F22,false);window.ApplyButton.PerformClick();Application.DoEvents();
                Assert(window.KeyNote.Text.Contains("ほかのアプリが使っている")&&tray.HotkeyValue=="Ctrl+Alt+Shift+F24"&&Field<HotkeyWindow>(tray,"nowDoingKey").Registered&&File.ReadAllText(ini).Contains("now_doing_hotkey=Ctrl+Alt+Shift+F24"),"A key another app holds is not saved and the previous key keeps working");
            }
            window.ClearButton.PerformClick();window.ApplyButton.PerformClick();Application.DoEvents();
            Assert(tray.HotkeyValue==null&&!File.ReadAllText(ini).Contains("now_doing_hotkey")&&Field<HotkeyWindow>(tray,"nowDoingKey")==null,"クリア and 適用 remove the key and its line");
            var colours=typeof(TrayContext).GetMethod("OnUserPreferenceChanged",BindingFlags.Instance|BindingFlags.NonPublic);
            var system=window.Chosen;system.Theme=ThemeMode.System;window.Choose(system);window.ApplyButton.PerformClick();
            window.ApplyPalette(ThemePalette.Resolve(ThemeMode.System).IsDark?ThemePalette.Light:ThemePalette.Dark);
            Task.Run(()=>colours.Invoke(tray,new object[]{null,new UserPreferenceChangedEventArgs(UserPreferenceCategory.General)})).Wait();
            Assert(Pump(()=>window.BackColor==ThemePalette.Resolve(ThemeMode.System).Surface),"A Windows colour change recolours the open settings window");
            window.KeyBox.Focus();Application.DoEvents();tray.ExitThread();
            Assert(window.IsDisposed&&Field<DoubleTapHook>(tray,"nowDoingTap")==null&&Field<HotkeyWindow>(tray,"nowDoingKey")==null,"Exiting with the settings window open leaves no key behind");
        }
        using(var show=new EventWaitHandle(false,EventResetMode.AutoReset))
        {
            var tray=new TrayContext(false,show,new FakeSource(),new ThemeSettings(Path.Combine(hookFixture,"settings-broken.ini")),new FakeLogin(),null,text=>{},null,null,nowDoingHotkey:"Shift+N");
            var window=OpenSettings(tray);
            Assert(window.KeyNote.Text.Contains("の書き方が違います")&&window.KeyBox.Text=="Shift+N"&&window.ApplyButton.Enabled,"A key written wrongly shows why when the settings window opens, and can be applied again");
            tray.ExitThread();
        }
        using(var show=new EventWaitHandle(false,EventResetMode.AutoReset))
        {
            // Someone who has not set up いまやってること gets none of it from the tray app.
            var tray=new TrayContext(false,show,new FakeSource(),new ThemeSettings(Path.Combine(hookFixture,"settings.ini")),new FakeLogin(),null,text=>{},null,null,nowDoing:NowDoingSettings.Parse(""));
            Assert(Field<DoubleTapHook>(tray,"nowDoingTap")==null&&Field<HotkeyWindow>(tray,"nowDoingKey")==null&&Field<AiDoneLog>(tray,"aiDone")==null&&Field<AiDoneDetailLog>(tray,"aiDoneDetail")==null,"Without the settings the tray app watches no keys and writes no AI done lines");
            tray.ExitThread();
        }
        using(var show=new EventWaitHandle(false,EventResetMode.AutoReset))
        {
            var reading=new TrayContext(false,show,new FakeSource(),new ThemeSettings(Path.Combine(hookFixture,"settings.ini")),new FakeLogin(),null,text=>{},null,null,nowDoing:NowDoingSettings.Parse("now_doing_note=C:\\N\\{yyyy-MM-dd}.md\n"));
            var quiet=new TrayContext(false,show,new FakeSource(),new ThemeSettings(Path.Combine(hookFixture,"settings.ini")),new FakeLogin(),null,text=>{},null,null,nowDoing:NowDoingSettings.Parse(""));
            var timer=Field<System.Windows.Forms.Timer>(reading,"nowDoingTimer");
            Assert(timer.Interval==30000&&timer.Enabled&&!Field<System.Windows.Forms.Timer>(quiet,"nowDoingTimer").Enabled,"The tray app reads the diary every 30 s only with now_doing_note");
            reading.ExitThread();quiet.ExitThread();
        }
        using(var show=new EventWaitHandle(false,EventResetMode.AutoReset))
        {
            var with=new TrayContext(false,show,new FakeSource(),new ThemeSettings(Path.Combine(hookFixture,"settings.ini")),new FakeLogin(),null,text=>{},null,null,nowDoing:NowDoingSettings.Parse("now_doing_reminder=python r.py\n"));
            var without=new TrayContext(false,show,new FakeSource(),new ThemeSettings(Path.Combine(hookFixture,"settings.ini")),new FakeLogin(),null,text=>{},null,null,nowDoing:NowDoingSettings.Parse(""));
            Func<TrayContext,bool> has=t=>Field<ContextMenuStrip>(t,"menu").Items.Cast<ToolStripItem>().Any(i=>i.Text=="まだのこと");
            Assert(has(with)&&!has(without),"The tray menu has まだのこと only when now_doing_reminder is set");
            with.ExitThread();without.ExitThread();
        }
        Assert(ReminderForm.MutexName("S-1")==@"Local\AIUsageManager.Reminder.S-1"&&ReminderForm.ShowEventName("S-1")==@"Local\AIUsageManager.Reminder.Show.S-1","The まだのこと window is kept to one per user, with its own signal to come forward");
        using(var show=new EventWaitHandle(false,EventResetMode.AutoReset))
        {
            var tray=new TrayContext(false,show,new FakeSource(),new ThemeSettings(Path.Combine(hookFixture,"settings.ini")),new FakeLogin(),null,text=>{},null,null,nowDoing:NowDoingSettings.Parse("now_doing_ai_done=on\n"));
            Assert(Field<AiDoneLog>(tray,"aiDone")!=null&&Field<AiDoneDetailLog>(tray,"aiDoneDetail")==null&&Field<DoubleTapHook>(tray,"nowDoingTap")==null,"now_doing_ai_done=on turns on only the AI done lines");
            tray.ExitThread();
        }
        using(var show=new EventWaitHandle(false,EventResetMode.AutoReset))
        {
            var tray=new TrayContext(false,show,new FakeSource(),new ThemeSettings(Path.Combine(hookFixture,"settings.ini")),new FakeLogin(),null,text=>{},null,null,nowDoing:NowDoingSettings.Parse("now_doing_ai_done=on\nnow_doing_ai_done_detail=on\n"));
            Assert(Field<AiDoneDetailLog>(tray,"aiDoneDetail")!=null&&Field<AiDoneLog>(tray,"aiDone")==null,"With the detail setting the tray app uses the detailed AI done lines");
            tray.ExitThread();
            var only=new TrayContext(false,show,new FakeSource(),new ThemeSettings(Path.Combine(hookFixture,"settings.ini")),new FakeLogin(),null,text=>{},null,null,nowDoing:NowDoingSettings.Parse("now_doing_ai_done_detail=on\n"));
            Assert(Field<AiDoneDetailLog>(tray,"aiDoneDetail")!=null&&Field<AiDoneDetailLog>(only,"aiDoneDetail")==null&&Field<AiDoneLog>(only,"aiDone")==null,"The detail setting alone writes no AI done lines");
            only.ExitThread();
        }
        using(var show=new EventWaitHandle(false,EventResetMode.AutoReset))
        {
            // Signing out writes the waiting AI done entries at once. When the sign-out is cancelled, quitting later writes
            // what came after, and nothing twice.
            string diary=Path.Combine(hookFixture,"2026-11-24.md");
            File.WriteAllText(diary,"# 日誌\n\n## 📝 日中ログ\n\n[09:00]\n📝 前\n\n## 次\n",new System.Text.UTF8Encoding(false));
            var detailOn=NowDoingSettings.Parse("now_doing_ai_done=on\nnow_doing_ai_done_detail=on\nnow_doing_note="+Path.Combine(hookFixture,"{yyyy-MM-dd}.md")+"\n");
            var tray=new TrayContext(false,show,new FakeSource(),new ThemeSettings(Path.Combine(hookFixture,"settings.ini")),new FakeLogin(),null,text=>{},null,null,nowDoing:detailOn);
            Type entryType=typeof(TrayContext).GetNestedType("DiaryEntry",BindingFlags.NonPublic);
            Func<int,string,object> entry=(minute,text)=>{
                object e=Activator.CreateInstance(entryType,true);
                entryType.GetField("Time").SetValue(e,new DateTime(2026,11,24,10,minute,0));
                entryType.GetField("Lines").SetValue(e,new[]{"[10:"+minute.ToString("00")+"]","🤖 "+text});
                return e;
            };
            object queue=Field<object>(tray,"doneQueue");
            queue.GetType().GetMethod("Enqueue").Invoke(queue,new[]{entry(10,"一つ目")});
            // An entry still being made off the UI thread when Windows signs out.
            var made=(System.Collections.IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(entryType));
            made.Add(entry(15,"作っている途中"));
            object making=typeof(Task).GetMethod("FromResult").MakeGenericMethod(made.GetType()).Invoke(null,new object[]{made});
            typeof(TrayContext).GetField("detailMaking",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(tray,making);
            typeof(TrayContext).GetMethod("OnSessionEnding",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(tray,new object[]{null,new SessionEndingEventArgs(SessionEndReasons.SystemShutdown)});
            queue.GetType().GetMethod("Enqueue").Invoke(queue,new[]{entry(20,"二つ目")});
            tray.ExitThread();
            string written=File.ReadAllText(diary);
            Func<string,int> count=t=>written.Split(new[]{t},StringSplitOptions.None).Length-1;
            Assert(count("一つ目")==1&&count("作っている途中")==1&&count("二つ目")==1,"After a cancelled sign-out, quitting still writes the AI done entries that came later, and none twice");
        }
        using(var show=new EventWaitHandle(false,EventResetMode.AutoReset))
        {
            var tray=new TrayContext(false,show,new FakeSource(),new ThemeSettings(Path.Combine(hookFixture,"settings.ini")),new FakeLogin(),null,text=>{},null,null,nowDoingHotkey:"Ctrl+Alt+Shift+F23");
            Assert(Field<DoubleTapHook>(tray,"nowDoingTap")==null&&Field<HotkeyWindow>(tray,"nowDoingKey").Registered,"A shortcut key setting installs no keyboard hook");
            tray.ExitThread();
        }
        using(var shown=new NowDoingForm(DateTime.Now,TodayView(),Actions(new List<string>(),null),ThemePalette.Light))
        {
            shown.Show();Application.DoEvents();
            string method=ForegroundWindow.Bring(shown.Handle,false);
            Assert(method=="SetForegroundWindow"||method=="AttachThreadInput"||method=="none","Bringing the window to the front without a key says how it went");
        }
        using(var popup=new PopupForm())
        {
            popup.SetWaiting(new WaitingList{Items=new[]{new WaitingItem{Key="Claude/q",Service="Claude",Place="P",App="claude",Reason=WaitReason.Question,Since=DateTimeOffset.Now}}},DateTimeOffset.Now);
            popup.OpenAt(new Point(400,700));popup.Refresh();Application.DoEvents();
            float s=Field<float>(popup,"scale");
            Func<float,float,int> hit=(x,y)=>{Point p=popup.PointToScreen(new Point((int)(x*s),(int)(y*s)));return SendMessage(popup.Handle,0x84,IntPtr.Zero,new IntPtr(((p.Y&0xffff)<<16)|(p.X&0xffff))).ToInt32();};
            Assert(hit(60,30)==2&&!popup.MaximizeBox,"The 使用量 window can be dragged by its heading, and a double click there does not maximize it");
            Assert(hit(200,100)==1,"A waiting item in the 使用量 window stays clickable");
            popup.Hide();
        }
    }
    static void SaveNowDoing(Form form,string name)
    {
        string output=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"screenshots");Directory.CreateDirectory(output);
        using(var image=new Bitmap(form.Width,form.Height)){form.DrawToBitmap(image,new Rectangle(Point.Empty,image.Size));image.Save(Path.Combine(output,name),ImageFormat.Png);}
    }
    static void CheckNowDoingWindow()
    {
        var written=new List<string>();var results=new Queue<NowDoingFailure>(new[]{NowDoingFailure.Busy,NowDoingFailure.None});
        var opened=new DateTime(2026,11,24,11,5,0);
        var view=new NowDoingView{Path=@"C:\Notes\2026年_日誌\2026-11-24 - 日誌.md",Heading="## 📝 日中ログ"};
        string[] samples={"メールの返信","見積の表を直している","設計メモを書いている","昼休み","買い物に出る","資料を読む","ストレッチ","会議の準備をしている。長い文は最後が省略されて1行に収まることを確かめるための文"};
        for(int i=0;i<8;i++)view.Records.Add(new NowDoingRecord{Time=(9+i/2).ToString("00")+":"+(i%2*30).ToString("00"),Text=samples[i]});
        using(var form=new NowDoingForm(opened,view,text=>{written.Add(text);return results.Dequeue();},f=>NowDoingNote.Message(f,null),ThemePalette.Light))
        {
            form.Show();Application.DoEvents();
            Assert(form.TopMost&&form.FormBorderStyle==FormBorderStyle.None&&form.Status=="Enter で日誌へ ／ Shift+Enter で改行 ／ Esc でやめる"&&!form.StatusIsFailure,"The いまやってること window is on top and says the keys");
            Assert(form.Page=="2026-11-24 - 日誌  ›  📝 日中ログ"&&form.Folder==@"C:\Notes\2026年_日誌","The いまやってること window shows the page, the section and the folder it writes to");
            Assert(form.ShownRecords.Count==NowDoingForm.MaxShown&&form.ShownRecords[0].Text==samples[7]&&form.ShownRecords[5].Text==samples[2],"The いまやってること window lists today's records, newest first, at most six");
            Assert(Field<TextBox>(form,"input").MaxLength==32767&&Field<TextBox>(form,"input").Multiline,"The いまやってること box takes several lines and long texts (the limits are checked on Enter and Ctrl+Enter)");
            SaveNowDoing(form,"now-doing-light.png");
            form.Input="  見積の表\tを直している ";form.Submit();
            Assert(form.Visible&&form.Input=="  見積の表\tを直している "&&form.Status=="日誌が使用中です。もう一度書いてください"&&form.StatusIsFailure,"A failed write keeps the window and the text, and shows the reason in red");
            form.Submit();
            Assert(!form.Visible&&written.Count==2&&written[0]=="見積の表 を直している"&&written[1]==written[0],"Enter again writes the cleaned text and closes the window");
        }
        var missing=new NowDoingView{Path=view.Path,Heading=view.Heading,Failure=NowDoingFailure.NoNote};
        using(var form=new NowDoingForm(opened,missing,text=>NowDoingFailure.None,f=>NowDoingNote.Message(f,null),ThemePalette.Dark))
        {
            form.Show();Application.DoEvents();
            Assert(form.Status=="今日の日誌がまだありません"&&form.StatusIsFailure&&form.Page=="2026-11-24 - 日誌  ›  📝 日中ログ","Without today's diary the window says so as soon as it opens, and still shows which page it means");
            SaveNowDoing(form,"now-doing-missing-dark.png");
        }
        var empty=new NowDoingView{Path=view.Path,Heading=view.Heading};
        using(var form=new NowDoingForm(opened,empty,text=>NowDoingFailure.None,f=>"",ThemePalette.Dark))
        {
            form.Show();Application.DoEvents();
            Assert(form.ShownRecords.Count==0&&!form.StatusIsFailure,"A diary without records opens without a failure");
            SaveNowDoing(form,"now-doing-empty-dark.png");
        }
        using(var form=new NowDoingForm(opened,new NowDoingView{Failure=NowDoingFailure.NoSetting},text=>NowDoingFailure.None,f=>NowDoingNote.Message(f,null),ThemePalette.Light))
        {
            form.Show();Application.DoEvents();
            Assert(form.Page=="書き込み先が決まっていません"&&form.Folder==""&&form.Status=="settings.ini に now_doing_note がありません","Without the setting the window says there is no page to write to");
        }
        using(var form=new NowDoingForm(opened,view,text=>{written.Add(text);return NowDoingFailure.None;},f=>"",ThemePalette.Light))
        {
            form.Show();Application.DoEvents();form.Input=" \t ";form.Submit();
            Assert(!form.Visible&&written.Count==2,"An empty line closes the window without writing");
        }
        using(var form=new NowDoingForm(opened,view,text=>{written.Add(text);return NowDoingFailure.None;},f=>"",ThemePalette.Light))
        {
            form.Show();Application.DoEvents();form.Input="x";
            var message=new Message();
            typeof(NowDoingForm).GetMethod("ProcessCmdKey",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(form,new object[]{message,Keys.Escape});
            Assert(!form.Visible&&written.Count==2,"Esc closes the window without writing");
        }
        var key=typeof(NowDoingForm).GetMethod("ProcessCmdKey",BindingFlags.Instance|BindingFlags.NonPublic);
        var sent=new List<string>();
        using(var form=new NowDoingForm(opened,view,text=>{written.Add(text);return NowDoingFailure.None;},f=>"",ThemePalette.Light,text=>{sent.Add(text);return true;}))
        {
            form.Show();Application.DoEvents();
            Assert(form.Status=="Enter で Claudian へ（日誌にも） ／ Ctrl+Enter で日誌だけ ／ Shift+Enter で改行","With Claudian on, the window says Enter sends to Claudian and Ctrl+Enter only writes");
            SaveNowDoing(form,"now-doing-claudian-light.png");
            form.Input="見積";key.Invoke(form,new object[]{new Message(),Keys.Enter});
            Assert(!form.Visible&&written.Count==3&&written[2]=="見積"&&sent.Count==1&&sent[0]=="見積","Enter writes the line to the diary, then hands it to Claudian and closes");
        }
        using(var form=new NowDoingForm(opened,view,text=>{written.Add(text);return NowDoingFailure.None;},f=>"",ThemePalette.Light,text=>{sent.Add(text);return true;}))
        {
            form.Show();Application.DoEvents();form.Input="日誌だけ";key.Invoke(form,new object[]{new Message(),Keys.Control|Keys.Enter});
            Assert(!form.Visible&&written.Count==4&&sent.Count==1,"Ctrl+Enter only writes to the diary and does not send to Claudian");
        }
        using(var form=new NowDoingForm(opened,view,text=>{written.Add(text);return NowDoingFailure.None;},f=>"",ThemePalette.Light,text=>{sent.Add(text);return false;}))
        {
            form.Show();Application.DoEvents();form.Input="送れない";key.Invoke(form,new object[]{new Message(),Keys.Enter});
            Assert(form.Visible&&form.Input==""&&form.StatusIsFailure&&form.Status==NowDoingForm.ClaudianFailed&&written.Count==5&&sent.Count==2,"When Claudian cannot be reached the line stays written once, the box is emptied and the window says so");
        }
        using(var form=new NowDoingForm(opened,view,text=>{written.Add(text);return NowDoingFailure.Busy;},f=>"busy",ThemePalette.Light,text=>{sent.Add(text);return true;}))
        {
            form.Show();Application.DoEvents();form.Input="書けない";key.Invoke(form,new object[]{new Message(),Keys.Enter});
            Assert(form.Visible&&form.Input=="書けない"&&sent.Count==2,"Nothing goes to Claudian when the diary cannot be written");
        }
        using(var form=new NowDoingForm(opened,view,text=>{written.Add(text);return NowDoingFailure.None;},f=>"",ThemePalette.Light))
        {
            form.Show();Application.DoEvents();form.Input="y";key.Invoke(form,new object[]{new Message(),Keys.Control|Keys.Enter});
            Assert(!form.Visible&&written[written.Count-1]=="y"&&sent.Count==2,"Without the setting Ctrl+Enter only writes to the diary");
        }
        var modes=new List<string>();
        Func<string,string,Task<NowDoingScriptResult>> mode=(m,x)=>{modes.Add(m);return Result(true,"");};
        using(var form=new NowDoingForm(opened,view,Actions(written,sent,mode),ThemePalette.Light))
        {
            form.Show();Application.DoEvents();int before=sent.Count;
            form.Input="送る文";form.Press(Keys.Enter);Pump(()=>!form.Visible);
            Assert(sent.Count==before+1&&modes[modes.Count-1]=="send","With Claudian on, Enter sends with the after script's send mode");
        }
        using(var form=new NowDoingForm(opened,view,Actions(written,sent,mode),ThemePalette.Light))
        {
            form.Show();Application.DoEvents();int before=sent.Count;
            form.Input="書くだけ";form.Press(Keys.Control|Keys.Enter);Pump(()=>!form.Visible);
            Assert(sent.Count==before&&modes[modes.Count-1]=="record","With Claudian on, Ctrl+Enter only writes, with the record mode");
        }
        var withButtons=Actions(written,sent);withButtons.Buttons=Buttons("⏱️ 作業|text:⏱️ ","🚶 散歩|record:🚶 散歩 ✅");
        using(var form=new NowDoingForm(opened,view,withButtons,ThemePalette.Light))
        {
            form.Show();Application.DoEvents();int before=sent.Count;
            form.PressButton(1);form.Input=form.Input+"25";form.Press(Keys.Enter);
            Assert(sent.Count==before+1&&sent[sent.Count-1]=="⏱️ 25","A text button's line is sent with Enter too");
        }
        using(var form=new NowDoingForm(opened,view,withButtons,ThemePalette.Light))
        {
            form.Show();Application.DoEvents();int before=sent.Count;
            form.PressButton(2);
            Assert(sent.Count==before&&written[written.Count-1]=="🚶 散歩 ✅","A record button only writes, also with Claudian on");
        }
    }
    // The window's actions for the tests: writing records the line, sending (when given) records the text.
    static NowDoingActions Actions(List<string> written,List<string> sent,Func<string,string,Task<NowDoingScriptResult>> after=null)
    {
        return new NowDoingActions{Write=t=>{written.Add(t);return NowDoingFailure.None;},Describe=f=>NowDoingNote.Message(f,null),
            Send=sent==null?null:(Func<string,bool>)(t=>{sent.Add(t);return true;}),After=after,ShowOutputMs=50};
    }
    static Task<NowDoingScriptResult> Result(bool ok,string output,string reason=null)
    {
        var done=new TaskCompletionSource<NowDoingScriptResult>();done.SetResult(new NowDoingScriptResult{Ok=ok,Output=output??"",Reason=reason});return done.Task;
    }
    static NowDoingView TodayView()
    {
        var view=new NowDoingView{Path=@"C:\Notes\2026年_日誌\2026-11-24 - 日誌.md",Heading="## 📝 日中ログ"};
        view.Records.Add(new NowDoingRecord{Time="09:00",Text="メールの返信"});view.Records.Add(new NowDoingRecord{Time="10:30",Text="見積の表を直している"});
        return view;
    }
    static void CheckNowDoingInput()
    {
        var opened=new DateTime(2026,11,24,11,5,0);var view=TodayView();
        var written=new List<string>();var sent=new List<string>();var calls=new List<string>();
        using(var form=new NowDoingForm(opened,view,Actions(written,null),ThemePalette.Light))
        {
            form.Show();Application.DoEvents();
            var box=Field<TextBox>(form,"input");int one=form.ClientSize.Height;
            form.Input="a";box.SelectionStart=1;form.Press(Keys.Shift|Keys.Enter);
            Assert(form.Input=="a\r\n"&&form.InputLines==2&&form.Visible&&written.Count==0,"Shift+Enter starts a new line in the いまやってること box");
            form.Input="一\r\n二\r\n三";Application.DoEvents();
            Assert(form.InputLines==3&&form.ClientSize.Height>one,"The いまやってること box grows with its lines");
            SaveNowDoing(form,"now-doing-multiline-light.png");
            form.Input=string.Join("\r\n",Enumerable.Range(1,10));Application.DoEvents();
            Assert(form.InputLines==6&&box.ScrollBars==ScrollBars.Vertical,"The box grows to six lines at most and scrolls after that");
            // The test's own text stands in for the clipboard, which other apps on this PC use too.
            var paste=(NowDoingTextBox)box;
            form.Input="";paste.PastedText=()=>"一\n二\r\n三";SendMessage(box.Handle,0x302,IntPtr.Zero,IntPtr.Zero);
            Assert(form.Input=="一\r\n二\r\n三","Pasted text keeps its line breaks, also when they are LF only");
            form.Input="x";paste.PastedText=()=>null;SendMessage(box.Handle,0x302,IntPtr.Zero,IntPtr.Zero);
            Assert(form.Input=="x","Pasting something that is not text changes nothing");
            form.Press(Keys.Control|Keys.A);
            Assert(box.SelectionLength==box.TextLength,"Ctrl+A selects the whole box");
            form.Input="a\r\nb";form.Press(Keys.Enter);
            Assert(!form.Visible&&written.Count==1&&written[0]=="a b","Enter writes the lines of the box as one line");
        }
        using(var form=new NowDoingForm(opened,view,Actions(written,sent),ThemePalette.Light))
        {
            form.Show();Application.DoEvents();
            form.Input=new string('あ',201);form.Press(Keys.Control|Keys.Enter);
            Assert(form.Visible&&form.Status==NowDoingForm.TooLongToRecord&&form.StatusIsFailure&&form.Input.Length==201&&written.Count==1,"More than 200 characters is not written with Ctrl+Enter, and the text stays");
            form.Input=new string('a',4001);form.Press(Keys.Enter);
            Assert(form.Visible&&form.Status==NowDoingForm.TooLongToSend&&form.StatusIsFailure&&written.Count==1&&sent.Count==0,"More than 4000 characters is neither written nor sent");
            form.Input="一行目\r\n二行目\r\n三行目";form.Press(Keys.Enter);
            Assert(!form.Visible&&written[1]=="一行目（Claudian へ・3行）"&&sent.Count==1&&sent[0]=="一行目\n二行目\n三行目","Enter writes the first line and sends the whole text");
        }
        using(var form=new NowDoingForm(opened,view,Actions(written,null),ThemePalette.Light))
        {
            form.Show();Application.DoEvents();
            var box=(NowDoingTextBox)Field<TextBox>(form,"input");box.Focus();
            // After a failed after script the window empties the box itself; then a long text is pasted and typed after.
            form.Input="x";form.Input="";
            string twenty=string.Join("\n",Enumerable.Range(1,20));
            box.PastedText=()=>twenty;SendMessage(box.Handle,0x302,IntPtr.Zero,IntPtr.Zero);Application.DoEvents();
            SendMessage(box.Handle,0x102,(IntPtr)'Z',IntPtr.Zero);
            Assert(form.InputLines==6&&form.Input==twenty.Replace("\n","\r\n")+"Z","Text in the box stays when the box starts to scroll after it was emptied by the window");
        }
        Func<string,string,Task<NowDoingScriptResult>> shows=(mode,text)=>{calls.Add(mode+"|"+text);return Result(true,"🚶 散歩 ✅\n2行目");};
        using(var form=new NowDoingForm(opened,view,Actions(written,null,shows),ThemePalette.Light))
        {
            form.Show();Application.DoEvents();
            form.Input="🚶 散歩";form.Press(Keys.Enter);
            Assert(calls.Count==1&&calls[0]=="record|🚶 散歩"&&written[2]=="🚶 散歩","The after script gets record and the written text");
            Assert(form.Visible&&form.Status=="🚶 散歩 ✅"&&!form.StatusIsFailure,"The first line of the after script shows in the window");
            Assert(Pump(()=>!form.Visible),"The window closes after showing the after script's line");
        }
        var pending=new TaskCompletionSource<NowDoingScriptResult>();
        using(var form=new NowDoingForm(opened,view,Actions(written,sent,(mode,text)=>{calls.Add(mode+"|"+text);return pending.Task;}),ThemePalette.Light))
        {
            form.Show();Application.DoEvents();
            form.Input="質問です\r\n続き";form.Press(Keys.Enter);
            Assert(form.Busy&&form.Status==NowDoingForm.Working&&sent.Count==1&&calls[1]=="send|質問です\n続き"&&written[3]=="質問です（Claudian へ・2行）","Enter runs the after script with send and the whole text, and waits for it");
            form.Press(Keys.Escape);form.Press(Keys.Enter);Application.DoEvents();
            Assert(form.Visible&&written.Count==4,"While the after script runs the window takes no keys");
            pending.SetResult(new NowDoingScriptResult{Ok=true,Output=""});
            Assert(Pump(()=>!form.Visible)&&sent.Count==2&&sent[1]=="質問です\n続き","Enter sends to Claudian after the after script ends, then closes");
        }
        Func<string,string,Task<NowDoingScriptResult>> fails=(mode,text)=>{calls.Add(mode+"|"+text);return Result(false,"","見出しが見つかりません");};
        using(var form=new NowDoingForm(opened,view,Actions(written,sent,fails),ThemePalette.Light))
        {
            form.Show();Application.DoEvents();
            form.Input="🚶 散歩";form.Press(Keys.Control|Keys.Enter);
            Assert(form.Visible&&form.Status=="日誌には書きました。そのあとの処理に失敗しました: 見出しが見つかりません"&&form.StatusIsFailure&&form.Input==""&&written.Count==5&&!form.Busy,"A failed after script keeps the window, empties the box and says the diary was written");
            SaveNowDoing(form,"now-doing-after-failed-light.png");
            form.Input="送る";form.Press(Keys.Enter);
            Assert(form.Visible&&sent.Count==3&&sent[2]=="送る"&&form.StatusIsFailure,"Enter still sends when the after script fails");
            // The window stays in front of Obsidian, so it must say the text did go to Claudian.
            Assert(form.Status=="日誌に書き、Claudian に送りました。そのあとの処理に失敗しました: 見出しが見つかりません","When the after script fails after sending, the window says the text was sent to Claudian");
            SaveNowDoing(form,"now-doing-sent-after-failed-light.png");
        }
    }
    static NowDoingButton[] Buttons(params string[] values)
    {
        var list=new NowDoingButton[NowDoingButton.Count];
        for(int i=0;i<values.Length;i++)if(values[i]!=null)list[i]=NowDoingButton.Parse(i+1,values[i]);
        return list;
    }
    static void CheckNowDoingButtons()
    {
        var opened=new DateTime(2026,11,24,11,5,0);var view=TodayView();
        var written=new List<string>();var calls=new List<string>();var clips=new List<string>();var apps=new List<string>();
        Func<string,string,Task<NowDoingScriptResult>> after=(mode,text)=>{calls.Add(mode+"|"+text);return Result(true,"");};
        Func<Task<NowDoingScriptResult>,NowDoingButton[],NowDoingActions> make=(copied,buttons)=>{
            var a=Actions(written,null,after);a.Buttons=buttons;a.Copy=command=>{calls.Add("copy|"+command);return copied;};
            a.SetClipboard=text=>{clips.Add(text);return true;};a.OpenApp=app=>{apps.Add(app);return true;};return a;
        };
        var nine=Buttons("🚶 散歩|record:🚶 散歩 ✅","☕ 休憩|record:☕ 休憩 ✅","📚 読書|record:📚 読書 ✅","🧹 片付け|record:🧹 片付け ✅",
            "⏱️ 作業|text:⏱️ ","🗒️ 議事|text:🗒️ ","📈 依頼文|copy:python r.py|open:claude://","🧘 ストレッチ|record:🧘 ストレッチ","📞 電話の記録をする|text:📞 ");
        using(var form=new NowDoingForm(opened,view,make(Result(true,"x"),nine),ThemePalette.Light))
        {
            form.Show();Application.DoEvents();
            float s=Field<float>(form,"scale");var controls=form.ButtonControls;
            var reading=controls.OrderBy(b=>b.Top).ThenBy(b=>b.Left).ToList();
            Assert(controls.Count==9&&controls.Select(b=>b.Text).SequenceEqual(nine.Select(b=>b.ShortLabel))&&reading.SequenceEqual(controls)&&controls[8].Text=="📞 電話の記録を","Buttons sit under the box in their order, with names cut at 8 characters");
            Assert(controls.Select(b=>b.Top).Distinct().Count()>=2&&controls.All(b=>b.Left>=(int)(20*s)-1&&b.Right<=form.ClientSize.Width-(int)(20*s)+1),"Buttons that do not fit wrap to the next row inside the window");
            Assert(controls.Min(b=>b.Top)>Field<TextBox>(form,"input").Bottom&&controls.Max(b=>b.Bottom)<=(int)(Field<float>(form,"statusTop")*s)+1,"Buttons sit between the box and the status line");
            Assert(Field<ToolTip>(form,"tips").GetToolTip(controls[4])=="⏱️ 作業（Alt+5）"&&controls[4].AccessibleName=="⏱️ 作業（Alt+5）","A button says its name and its Alt key");
            SaveNowDoing(form,"now-doing-buttons-light.png");
            controls[5].PerformClick();
            Assert(form.Input=="🗒️ "&&Field<TextBox>(form,"input").SelectionStart==form.Input.Length&&form.Visible,"Clicking a text button puts its text in the box");
        }
        var three=Buttons("🚶 散歩|record:🚶 散歩 ✅",null,null,null,"⏱️ 作業|text:⏱️ ",null,"📈 依頼文|copy:python r.py|open:claude://");
        using(var form=new NowDoingForm(opened,view,make(Result(true,"x"),three),ThemePalette.Light))
        {
            form.Show();Application.DoEvents();
            form.Press(Keys.Alt|Keys.D5);
            Assert(form.Input=="⏱️ "&&Field<TextBox>(form,"input").SelectionStart==form.Input.Length,"Alt+number presses that button and leaves the caret at the end");
            form.Input="";form.Press(Keys.Alt|Keys.D8);form.Press(Keys.Alt|Keys.D2);
            Assert(form.Input==""&&form.Visible&&written.Count==0,"Alt with a number that has no button does nothing");
            form.Press(Keys.Alt|Keys.D1);
            Assert(written.Count==1&&written[0]=="🚶 散歩 ✅"&&calls.Last()=="record|🚶 散歩 ✅"&&!form.Visible,"A record button writes its text and runs the after script");
        }
        using(var form=new NowDoingForm(opened,view,make(Result(true,"依頼文\n2行目"),three),ThemePalette.Light))
        {
            form.Show();Application.DoEvents();
            form.PressButton(7);
            Assert(calls.Last()=="copy|python r.py"&&clips.Count==1&&clips[0]=="依頼文\r\n2行目"&&apps.Count==1&&apps[0]=="claude"&&form.Status==NowDoingForm.Copied,"A copy button puts the output in the clipboard and opens the app");
            Assert(Pump(()=>!form.Visible),"The window closes after a copy");
        }
        using(var form=new NowDoingForm(opened,view,make(Result(false,"","今日の依頼文がありません"),three),ThemePalette.Light))
        {
            form.Show();Application.DoEvents();
            form.Press(Keys.Alt|Keys.D7);
            Assert(clips.Count==1&&apps.Count==1&&form.Visible&&!form.Busy&&form.StatusIsFailure&&form.Status=="コピーできませんでした: 今日の依頼文がありません","A failed copy changes nothing and says why");
        }
        using(var form=new NowDoingForm(opened,view,make(Result(true,""),three),ThemePalette.Light))
        {
            form.Show();Application.DoEvents();form.PressButton(7);
            Assert(clips.Count==1&&apps.Count==1&&form.Status=="コピーできませんでした: 出力が空です","A copy with no output changes nothing");
        }
        var busyClipboard=make(Result(true,"x"),three);busyClipboard.SetClipboard=text=>false;
        using(var form=new NowDoingForm(opened,view,busyClipboard,ThemePalette.Light))
        {
            form.Show();Application.DoEvents();form.PressButton(7);
            Assert(apps.Count==1&&form.Visible&&form.StatusIsFailure&&form.Status==NowDoingForm.ClipboardBusy,"When the clipboard cannot be set the app is not opened");
        }
        var wrong=make(Result(true,"x"),three);wrong.Notice=NowDoingButton.Problem(new[]{2,5});
        using(var form=new NowDoingForm(opened,view,wrong,ThemePalette.Dark))
        {
            form.Show();Application.DoEvents();
            Assert(form.Footer.Count==1&&form.Footer[0]=="settings.ini の now_doing_button2・now_doing_button5 の書き方が違います","Wrong buttons are named at the bottom of the window");
            SaveNowDoing(form,"now-doing-button-problem-dark.png");
        }
    }
    // The まだのこと window with actions that only record what they were asked to do.
    static ReminderListing ReminderLines(DateTime day,string output)
    {
        return new ReminderListing{Date=day,Note=@"C:\Notes\2026年_日誌\2026-12-01 - 日誌.md",Result=new NowDoingScriptResult{Ok=true,Output=output},Items=ReminderList.Parse(output)};
    }
    static bool Draws(Form form)
    {
        try{using(var image=new Bitmap(form.Width,form.Height))form.DrawToBitmap(image,new Rectangle(Point.Empty,image.Size));return true;}
        catch(ArgumentException){return false;}
    }
    static void Wait(int ms) { var until=DateTime.UtcNow.AddMilliseconds(ms);while(DateTime.UtcNow<until){Application.DoEvents();Thread.Sleep(5);} }
    static void CheckReminderWindow()
    {
        var day=new DateTime(2026,12,1,13,20,0);var clock=day;
        int lists=0;var started=new List<string>();var done=new List<string>();
        string three="08:00 🎯 打ち合わせの資料を作る\n⚠️ 傘を持って出る\n21:00 🌙 振り返り";
        Func<string,ReminderActions> make=output=>new ReminderActions{
            List=token=>{lists++;return Task.FromResult(ReminderLines(day,output));},
            Start=text=>{started.Add(text);return NowDoingFailure.None;},
            Done=(note,line)=>{done.Add(note+"|"+line);return Result(true,"✅ 済みにしました\n2行目");},
            Describe=f=>NowDoingNote.Message(f,null),OpenNote=note=>true,Now=()=>clock};
        using(var form=new ReminderForm(make(three),ThemePalette.Light))
        {
            form.Show();Pump(()=>form.Items.Count==3);
            Assert(form.Items.Select(i=>i.Line).SequenceEqual(three.Split('\n'))&&form.StartButtons.Count==3&&form.DoneButtons.Count==3,"The まだのこと window shows each item with 着手 and 済み");
            Assert(!form.TopMost,"The まだのこと window does not stay on top");
            SaveNowDoing(form,"reminder-light.png");
            int before=lists;
            form.StartButtons[0].PerformClick();Pump(()=>lists>before);
            Assert(started.SequenceEqual(new[]{"🎯 打ち合わせの資料を作る"})&&form.Status==ReminderForm.Written&&lists==before+1,"着手 writes the item's text without its time and reads the list again");
            form.Refresh();Application.DoEvents();
            Assert(Draws(form),"The まだのこと window can still be drawn after its list is read again");
            before=lists;
            form.DoneButtons[1].PerformClick();Pump(()=>lists>before);
            Assert(done.SequenceEqual(new[]{@"C:\Notes\2026年_日誌\2026-12-01 - 日誌.md|⚠️ 傘を持って出る"})&&form.Status=="✅ 済みにしました"&&!form.StatusIsFailure,"済み runs the 済み script with the diary and the printed line, shows its first line and reads the list again");
        }
        var pending=new TaskCompletionSource<NowDoingScriptResult>();
        var slow=make(three);slow.Done=(note,line)=>{done.Add(line);return pending.Task;};slow.RefreshMs=50;
        using(var form=new ReminderForm(slow,ThemePalette.Dark))
        {
            form.Show();Pump(()=>form.Items.Count==3);
            done.Clear();int before=lists;
            form.DoneButtons[2].PerformClick();Application.DoEvents();
            Assert(form.Busy&&form.StartButtons.Concat(form.DoneButtons).All(b=>!b.Enabled),"While 済み runs, no 着手 or 済み can be pressed");
            form.DoneButtons[2].PerformClick();form.Close();Wait(300);
            Assert(done.Count==1&&form.Visible&&lists==before,"済み runs once, the window cannot be closed and the list is not read again meanwhile");
            pending.SetResult(new NowDoingScriptResult{Ok=true,Output="✅ 振り返り"});
            Pump(()=>lists>before);
            Assert(!form.Busy&&form.Status=="✅ 振り返り"&&form.StartButtons.All(b=>b.Enabled),"After 済み the buttons work again and the list is read");
            Assert(Pump(()=>lists>before+1),"The list is read again every RefreshMs while the window is open");
            SaveNowDoing(form,"reminder-dark.png");
        }
        var failing=make(three);failing.Done=(note,line)=>Result(false,"","日誌の中に見つかりません");
        using(var form=new ReminderForm(failing,ThemePalette.Light))
        {
            form.Show();Pump(()=>form.Items.Count==3);int before=lists;
            form.DoneButtons[0].PerformClick();Pump(()=>form.StatusIsFailure);
            Assert(form.Status=="日誌の中に見つかりません"&&lists==before&&!form.Busy,"A failed 済み shows its reason and keeps the list as it was");
        }
        var noDone=make(three);noDone.Done=null;
        using(var form=new ReminderForm(noDone,ThemePalette.Light)){form.Show();Pump(()=>form.Items.Count==3);Assert(form.DoneButtons.Count==0&&form.StartButtons.Count==3,"Without now_doing_done there is no 済み");}
        var broken=make(three);broken.List=token=>Task.FromResult(new ReminderListing{Date=day,Note="x.md",Result=new NowDoingScriptResult{Reason="時間切れ（3秒）"}});
        using(var form=new ReminderForm(broken,ThemePalette.Light)){form.Show();Pump(()=>form.Status!="");Assert(form.Items.Count==0&&form.Status=="時間切れ（3秒）"&&form.StatusIsFailure,"A failed reminder script shows its reason instead of the list");}
        var missing=make(three);missing.List=token=>Task.FromResult(new ReminderListing{Date=day,Note="x.md",Failure=NowDoingFailure.NoNote});
        using(var form=new ReminderForm(missing,ThemePalette.Light)){form.Show();Pump(()=>form.Status!="");Assert(form.Items.Count==0&&form.Status==NowDoingNote.Message(NowDoingFailure.NoNote,null),"A missing diary is said in the window");}
        using(var form=new ReminderForm(make(""),ThemePalette.Light)){form.Show();Pump(()=>form.Status!="");Assert(form.Items.Count==0&&form.Status==ReminderForm.NoItems&&!form.StatusIsFailure,"No items says まだのことはありません");}
        using(var form=new ReminderForm(new ReminderActions{Problem=ReminderNote.MissingList,Describe=f=>"",Now=()=>day},ThemePalette.Light)){form.Show();Application.DoEvents();Assert(form.Status==ReminderNote.MissingList&&form.Items.Count==0,"Without now_doing_reminder the window says so");}
        var later=make(three);
        using(var form=new ReminderForm(later,ThemePalette.Light))
        {
            form.Show();Pump(()=>form.Items.Count==3);started.Clear();int before=lists;
            clock=day.AddDays(1);
            form.StartButtons[0].PerformClick();Pump(()=>lists>before);
            Assert(started.Count==0&&form.Status==ReminderForm.DateChanged,"After midnight 着手 writes nothing and the list is read again");
            clock=day;
        }
        // Reading the same list again keeps the rows (the scroll position and keyboard focus stay); only the time colours follow the clock.
        var steady=make("08:00 🎯 打ち合わせの資料を作る\n⚠️ 傘を持って出る");steady.RefreshMs=50;
        clock=new DateTime(2026,12,1,7,59,0);
        using(var form=new ReminderForm(steady,ThemePalette.Light))
        {
            form.Show();Pump(()=>form.Items.Count==2);
            Button first=form.StartButtons[0];
            Label time=Field<Panel>(form,"rows").Controls.OfType<Label>().First(l=>l.Text=="08:00");
            Assert(time.ForeColor==ThemePalette.Light.Muted,"A time still to come is grey");
            int before=lists;
            clock=new DateTime(2026,12,1,8,0,0);
            Pump(()=>lists>before+1);
            Assert(ReferenceEquals(form.StartButtons[0],first)&&!time.IsDisposed,"Reading the same list again keeps the rows");
            Assert(time.ForeColor==ThemePalette.Light.Warning,"A time that has come turns to the warning colour without a new list");
        }
        clock=day;
        string twenty=string.Join("\n",Enumerable.Range(1,20).Select(i=>"項目 "+i));
        using(var form=new ReminderForm(make(twenty),ThemePalette.Light))
        {
            form.Show();Pump(()=>form.Items.Count==20);
            Assert(form.StartButtons.Count==20&&form.Height<=Screen.FromControl(form).WorkingArea.Height,"Twenty items fit the screen and scroll");
        }
    }
    static void CheckNowDoingTodo()
    {
        var opened=new DateTime(2026,11,24,11,5,0);var view=TodayView();var written=new List<string>();
        int plainTop;
        using(var plain=new NowDoingForm(opened,view,Actions(written,null),ThemePalette.Light)){plain.Show();Application.DoEvents();plainTop=Field<TextBox>(plain,"input").Top;}
        var listed=Actions(written,null);listed.List=token=>Result(true,"🚶 散歩がまだ\nDW#1 見積\n\n  ⚠️ 注意  \n📈 今日の1%\n六行目\n七行目");
        using(var form=new NowDoingForm(opened,view,listed,ThemePalette.Light))
        {
            form.Show();Application.DoEvents();
            Assert(form.Todo.SequenceEqual(new[]{"🚶 散歩がまだ","DW#1 見積","⚠️ 注意","📈 今日の1%","六行目"}),"The list script's lines show as まだのこと, at most five, without blank lines");
            Assert(Field<TextBox>(form,"input").Top>plainTop&&form.Footer.Count==0,"まだのこと sits above the box");
            SaveNowDoing(form,"now-doing-todo-light.png");
        }
        // The list arrives after the window is shown and moves the box and the buttons down: they must be drawn again
        // where they are now (Windows keeps the old pixels of a moved control unless it is asked to draw it again).
        var later=new TaskCompletionSource<NowDoingScriptResult>();
        var withButtons=Actions(written,null);withButtons.List=token=>later.Task;
        withButtons.Buttons=Buttons("🚶 散歩|record:🚶 散歩 ✅","☕ 休憩|record:☕ 休憩 ✅",null,null,"⏱️ 作業|text:⏱️ ");
        using(var form=new NowDoingForm(opened,view,withButtons,ThemePalette.Light))
        {
            form.Show();Application.DoEvents();form.Refresh();
            var painted=new Dictionary<Button,int>();
            foreach(Button b in form.ButtonControls){Button button=b;painted[button]=0;button.Paint+=(s,e)=>painted[button]++;}
            int top=form.ButtonControls[0].Top;
            later.SetResult(new NowDoingScriptResult{Ok=true,Output="一つ目\n二つ目"});
            Pump(()=>form.Todo.Count==2);
            Assert(form.ButtonControls[0].Top>top,"The buttons move down when まだのこと arrives");
            Assert(Pump(()=>painted.Values.All(n=>n>0)),"Every button is drawn again after まだのこと arrives");
        }
        var empty=Actions(written,null);empty.List=token=>Result(true,"");
        using(var form=new NowDoingForm(opened,view,empty,ThemePalette.Light))
        {
            form.Show();Application.DoEvents();
            Assert(form.Todo.Count==0&&form.Footer.Count==0&&Field<TextBox>(form,"input").Top==plainTop,"A list script that prints nothing shows no まだのこと");
        }
        var failing=Actions(written,null);failing.List=token=>Result(false,"","時間切れ（3秒）");
        using(var form=new NowDoingForm(opened,view,failing,ThemePalette.Dark))
        {
            form.Show();Application.DoEvents();
            Assert(form.Todo.Count==0&&form.Footer.Count==1&&form.Footer[0]==NowDoingForm.TodoFailed,"A failed list script shows no list and a small note at the bottom");
            SaveNowDoing(form,"now-doing-todo-failed-dark.png");
        }
        CancellationToken seen=CancellationToken.None;
        var hanging=Actions(written,null);hanging.List=token=>{seen=token;return new TaskCompletionSource<NowDoingScriptResult>().Task;};
        using(var form=new NowDoingForm(opened,view,hanging,ThemePalette.Light))
        {
            form.Show();Application.DoEvents();
            Assert(seen.CanBeCanceled&&!seen.IsCancellationRequested,"The list script runs while the window is open");
            form.Close();Application.DoEvents();
            Assert(seen.IsCancellationRequested,"Closing the window stops a list script that is still running");
        }
        // 着手 from a まだのこと line: the line becomes `📝 着手: …` in the 日中ログ.
        MethodInfo click=typeof(Control).GetMethod("OnClick",BindingFlags.Instance|BindingFlags.NonPublic);
        var afterCalls=new List<string>();
        var starting=Actions(written,null,(m,x)=>{afterCalls.Add(m);return Result(true,"");});starting.List=token=>Result(true,"DW#1 見積\n⚠️ 注意");
        using(var form=new NowDoingForm(opened,view,starting,ThemePalette.Light))
        {
            form.Show();Pump(()=>form.TodoLabels.Count==2);
            Assert(form.TodoLabels.All(l=>l.Cursor==Cursors.Hand&&Field<ToolTip>(form,"tips").GetToolTip(l)=="押すと「着手」を日誌に書きます"),"まだのこと lines look pressable");
            SaveNowDoing(form,"now-doing-todo-press-light.png");
            click.Invoke(form.TodoLabels[1],new object[]{EventArgs.Empty});
            Assert(written[written.Count-1]=="着手: ⚠️ 注意"&&!form.Visible&&afterCalls.Count==0,"A まだのこと line writes 着手 and closes the window, without the after script");
        }
        var timed=Actions(written,null);timed.List=token=>Result(true,"08:00 🎯 資料を作る");
        using(var form=new NowDoingForm(opened,view,timed,ThemePalette.Light))
        {
            form.Show();Pump(()=>form.TodoLabels.Count==1);
            click.Invoke(form.TodoLabels[0],new object[]{EventArgs.Empty});
            Assert(written[written.Count-1]=="着手: 🎯 資料を作る","A time at the head of a まだのこと line is left out");
        }
        var keep=Actions(written,null);keep.List=token=>Result(true,"DW#1 見積");
        using(var form=new NowDoingForm(opened,view,keep,ThemePalette.Light))
        {
            form.Show();Pump(()=>form.TodoLabels.Count==1);
            form.Input="送る文";click.Invoke(form.TodoLabels[0],new object[]{EventArgs.Empty});
            Assert(form.Visible&&form.Input=="送る文"&&form.Status=="日誌に書きました"&&!form.StatusIsFailure&&written[written.Count-1]=="着手: DW#1 見積","With text in the box, 着手 keeps the window and the text");
        }
        var held=new NowDoingActions{Write=x=>NowDoingFailure.Busy,Describe=f=>NowDoingNote.Message(f,null),ShowOutputMs=50};held.List=token=>Result(true,"DW#1 見積");
        using(var form=new NowDoingForm(opened,view,held,ThemePalette.Light))
        {
            form.Show();Pump(()=>form.TodoLabels.Count==1);
            click.Invoke(form.TodoLabels[0],new object[]{EventArgs.Empty});
            Assert(form.Visible&&form.StatusIsFailure&&form.Status=="日誌が使用中です。もう一度書いてください","A 着手 that cannot be written says why and keeps the window");
        }
        Assert(NowDoingForm.RecordRows(8,600,400,26)==6&&NowDoingForm.RecordRows(8,500,400,26)==3&&NowDoingForm.RecordRows(8,420,400,26)==3
            &&NowDoingForm.RecordRows(8,530,400,26)==5&&NowDoingForm.RecordRows(2,100,400,26)==2&&NowDoingForm.RecordRows(0,600,400,26)==1,"Fewer of today's records are shown on a short screen, never fewer than three");
    }
    [STAThread]
    static int Main()
    {
        Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
        // An error inside a window's message handling fails the run instead of waiting on Windows' error dialog.
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
        // DoEvents is not a persistent Application.Run loop. Keep a UI context installed
        // so worker continuations return to this test's UI thread, including while hidden.
        WindowsFormsSynchronizationContext.AutoInstall=false;
        SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
        TrayContext context=null;
        try
        {
            string fixture=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"test-fixtures",Guid.NewGuid().ToString("N"));Directory.CreateDirectory(fixture);
            string path=Path.Combine(fixture,"settings.ini");var settings=new ThemeSettings(path);CheckSettings(settings,path);
            CheckNowDoingWindow();
            CheckNowDoingInput();
            CheckNowDoingButtons();
            CheckNowDoingTodo();
            CheckReminderWindow();
            CheckHotkeyAndDrag();
            CheckSettingsForm();
            using(var signal=new EventWaitHandle(false,EventResetMode.AutoReset))
            using(var refreshSignal=new EventWaitHandle(false,EventResetMode.AutoReset))
            using(var snapshots=new SnapshotServer("AIUsageManager.UiTests."+Guid.NewGuid().ToString("N")))
            {
                var source=new FakeSource();var login=new FakeLogin();var notices=new List<string>();context=new TrayContext(false,signal,source,settings,login,null,text=>notices.Add(text),snapshots,refreshSignal);
                var popup=Field<PopupForm>(context,"popup");var refresh=Field<Button>(popup,"refresh");
                var row=Field<UsageRow[]>(popup,"rows").Last();
                var authMissing=ServiceUsage.Empty("Grok","ログインが必要です");authMissing.NeedsLogin=true;
                row.Usage=authMissing;
                Assert(row.Controls.OfType<Button>().Any(b=>b.Text.Contains("ログイン")),"Authentication failure exposes a login button");
                var claudeNeeds=ServiceUsage.Empty("Claude","Claude Code で再ログインが必要です");claudeNeeds.NeedsLogin=true;
                Assert(UsageRow.ShowsLogin(claudeNeeds)&&UsageRow.ShowsLogin(authMissing)&&!UsageRow.ShowsLogin(ServiceUsage.Empty("Claude","")),"Login button appears for Claude, Codex and Grok when login is needed");
                Assert(Program.LoginService(new[]{"--login-claude"})=="Claude"&&Program.LoginService(new[]{"--login-codex"})=="Codex"&&Program.LoginService(new[]{"--login-grok"})=="Grok"&&Program.LoginService(new[]{"--login-other"})==null&&Program.LoginService(new[]{"--login-claude","x"})==null,"Start arguments request login only for the three known services");
                Assert(Program.WidgetFetch(new[]{"--widget-data"})==false&&Program.WidgetFetch(new[]{"--widget-refresh"})==true&&Program.WidgetFetch(new[]{"--widget-sample"})==null&&Program.WidgetFetch(new[]{"--widget-data","--widget-refresh"})==null,"The widget's 5-minute fetch is a timed one and its 更新 is one by hand");
                Assert(Program.ShowsRunningApp(new string[0])&&Program.ShowsRunningApp(new[]{"--show"})&&!Program.ShowsRunningApp(new[]{"--background"})&&!Program.ShowsRunningApp(new[]{"--refresh"})&&!Program.ShowsRunningApp(new[]{"--login-codex"}),"A second start opens the running app's window, but not a start in the background");
                var three=new ServiceUsage{Name="Claude",Plan="Max",Source="オンライン",RecordedAt=DateTimeOffset.Now};
                three.Windows.Add(UsageWindow.FiveHour(10,DateTimeOffset.Now.AddHours(3)));three.Windows.Add(UsageWindow.Week(20,DateTimeOffset.Now.AddDays(3)));three.Windows.Add(UsageWindow.Scoped("Fable",96,DateTimeOffset.Now.AddDays(3)));
                var paintRow=new UsageRow{Width=388,Height=110};paintRow.Usage=three;
                using(var image=new Bitmap(388,110))paintRow.DrawToBitmap(image,new Rectangle(0,0,388,110));
                Assert(paintRow.AccessibleName.Contains("5時間 10%")&&paintRow.AccessibleName.Contains("週 20%")&&paintRow.AccessibleName.Contains("週（Fable） 96%"),"Popup row with three Claude windows paints and names all three");
                Assert(UsageRow.ResetText(three.Windows[1],3,DateTimeOffset.Now).StartsWith("リセットまで")&&!UsageRow.ResetText(three.Windows[1],4,DateTimeOffset.Now).Contains("リセットまで"),"Popup uses short reset text when four windows share a row");
                Assert(UsageRow.Caption(three.Windows[2],3)=="Fable"&&UsageRow.Caption(three.Windows[0],3)=="5h"&&UsageRow.Caption(three.Windows[1],2)=="週"&&UsageRow.Caption(UsageWindow.Scoped("Fable",1,null),2)=="週（Fable）","Popup uses short captions only when three or more windows share a row");
                var single=new ServiceUsage{Name="Claude",Plan="Ultra",Source="オンライン",RecordedAt=DateTimeOffset.Now};single.Windows.Add(UsageWindow.Week(40,DateTimeOffset.Now.AddDays(3)));
                paintRow.Usage=single;using(var image=new Bitmap(388,110))paintRow.DrawToBitmap(image,new Rectangle(0,0,388,110));
                Assert(paintRow.AccessibleName.Contains("週 40%")&&!paintRow.AccessibleName.Contains("5時間"),"Popup row with one window paints without a 5-hour column");
                var paced=new ServiceUsage{Name="Claude",Plan="Ultra",Source="オンライン",RecordedAt=DateTimeOffset.Now};paced.Windows.Add(UsageWindow.Week(82,DateTimeOffset.Now.AddDays(1)));
                paced.Windows[0].Pace=UsagePace.Adaptive(paced.Windows[0],DateTimeOffset.Now,10.91/24,0.2,0.6,144.58,7,14,16.27,24,true,new[]{0.2,0.6,0.2},"");
                var pacedAlert=UsageAlerts.ForDisplay(paced,DateTimeOffset.Now).Single();
                var asLong=new UsageAlert{Informational=true,Title=pacedAlert.Title,Detail=pacedAlert.Detail,Brief=pacedAlert.Detail};
                Assert(UsageRow.AlertHeight(pacedAlert)<=66&&UsageRow.AlertHeight(asLong)>=90,"A forecast box shows its short line in at most two lines, not the full text ("+UsageRow.AlertHeight(pacedAlert)+" / "+UsageRow.AlertHeight(asLong)+")");
                paintRow.Usage=paced;using(var image=new Bitmap(388,200))paintRow.DrawToBitmap(image,new Rectangle(0,0,388,200));
                var tipLines=paintRow.TipText.Split('\n');
                Assert(tipLines.Contains(pacedAlert.Title)&&paintRow.TipText.Contains(pacedAlert.Detail)&&tipLines.All(line=>line.Length<=70),"Pointing at a row shows each forecast's title on its own line and its full text");
                paintRow.Dispose();
                var timer=Field<System.Windows.Forms.Timer>(context,"refreshTimer");
                var menu=Field<ContextMenuStrip>(context,"menu");
                var widgets=Field<ToolStripMenuItem>(context,"widgetMenu");
                var darkPalette=ThemePalette.Resolve(ThemeMode.Dark);var lightPalette=ThemePalette.Resolve(ThemeMode.Light);
                var shownSettings=OpenSettings(context);string shownTheme=shownSettings.ThemeChoice.Text;shownSettings.Close();Application.DoEvents();
                Assert(shownTheme=="ダーク"&&popup.BackColor==darkPalette.Surface,"Startup restores selected dark appearance");
                Assert(timer.Interval==300000,"Default refresh is five minutes");
                Assert(Pump(()=>source.Calls==1)&&!source.LastManual,"Startup refresh runs on the message loop as a timed refresh");
                var learning=Field<ToolStripMenuItem>(context,"learningMenu");
                Assert(!learning.Enabled&&!context.ClearLearningHistory(()=>true),"History deletion cannot overlap an active fetch");
                refresh.PerformClick();Application.DoEvents();Assert(source.Calls==1&&!refresh.Enabled,"Refresh overlap blocked while loading");
                source.Complete();Assert(Pump(()=>refresh.Enabled),"Background completion enables refresh");
                Assert(learning.Enabled&&learning.DropDownItems.Count==2,"Learning status and deletion are available after refresh");
                Assert(context.ClearLearningHistory(()=> {
                    var task=(Task)typeof(TrayContext).GetMethod("RefreshUsage",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(context,new object[]{false});
                    Application.DoEvents();
                    return task.IsCompleted&&source.Calls==1;
                }),"Refresh during modal deletion confirmation is blocked and deletion succeeds");
                Assert(popup.Controls.Cast<Control>().All(c=>c.BackColor==darkPalette.Surface),"Data refresh retains dark rows and buttons");
                CaptureMenu(menu,widgets);
                ApplySettings(context,v=>v.Theme=ThemeMode.Light);
                Assert(popup.BackColor==lightPalette.Surface&&settings.Load()==ThemeMode.Light,"The settings window immediately applies and saves light appearance");
                Assert(menu.BackColor==lightPalette.Surface&&widgets.DropDown.BackColor==lightPalette.Surface,"Both menu levels follow selected appearance");
                Assert(widgets.DropDownItems.Count==2&&widgets.DropDown.BackColor==lightPalette.Surface,"Widget actions are available and follow the selected appearance");
                ApplySettings(context,v=>v.Theme=ThemeMode.System);
                Assert(settings.Load()==ThemeMode.System,"Automatic appearance is independently selectable and saved");
                var systemPalette=ThemePalette.Resolve(ThemeMode.System);
                popup.ApplyTheme(systemPalette.IsDark?ThemePalette.Light:ThemePalette.Dark);
                var preference=typeof(TrayContext).GetMethod("OnUserPreferenceChanged",BindingFlags.Instance|BindingFlags.NonPublic);
                Task.Run(()=>preference.Invoke(context,new object[]{null,new UserPreferenceChangedEventArgs(UserPreferenceCategory.General)})).Wait();
                Assert(Pump(()=>popup.BackColor==systemPalette.Surface),"System preference notification safely updates UI from worker thread");
                ApplySettings(context,v=>v.Theme=ThemeMode.Dark);
                Assert(popup.BackColor==darkPalette.Surface&&settings.Load()==ThemeMode.Dark,"Dark appearance can be restored without restarting");
                signal.Set();Assert(Pump(()=>popup.Visible),"Second-instance signal opens popup");
                Assert(Screen.FromControl(popup).WorkingArea.Contains(popup.Bounds),"Popup fits current monitor work area");
                refresh.PerformClick();Assert(Pump(()=>source.Calls==2)&&source.LastManual,"Manual refresh requests new values as a refresh by hand");
                source.Complete();Assert(Pump(()=>refresh.Enabled),"Manual refresh finishes");
                popup.Close();Application.DoEvents();Assert(!popup.Visible&&!popup.IsDisposed,"Window close hides and retains tray popup");
                var shutdown=new FormClosingEventArgs(CloseReason.WindowsShutDown,false);
                typeof(PopupForm).GetMethod("OnFormClosing",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(popup,new object[]{shutdown});
                Assert(!shutdown.Cancel,"Popup never vetoes Windows shutdown");
                timer.Interval=35;
                bool timerFired=Pump(()=>source.Calls==3);
                Assert(timerFired,"Real timer tick triggers background refresh (calls="+source.Calls+", timer="+timer.Enabled+", refreshing="+Field<bool>(context,"refreshing")+", clearing="+Field<bool>(context,"clearingHistory")+")");
                Application.DoEvents();Assert(source.Calls==3&&!timer.Enabled&&!source.LastManual,"Timer pauses while request pending, and its refresh is a timed one");
                // Only this check uses the accelerated timer. A 35 ms restart during later
                // asynchronous completions would request unrelated fake responses on slower CI.
                timer.Interval=300000;
                source.Complete();Assert(Pump(()=>refresh.Enabled),"Timer refresh completes");
                timer.Stop();popup.OpenAt(new Point(300,500));
                row.Usage=authMissing;
                row.Controls.OfType<Button>().Single().PerformClick();
                Assert(Pump(()=>login.Calls==1)&&login.Service=="Grok"&&!popup.Visible,"Login button starts official authentication for its service");
                var loginMenu=Field<ToolStripMenuItem>(context,"loginMenu");
                Assert(string.Join("|",loginMenu.DropDownItems.Cast<ToolStripItem>().Select(i=>i.Text))=="Claude にログイン|Codex にログイン|Grok にログイン","Login menu lists Claude, Codex and Grok");
                loginMenu.DropDownItems[0].PerformClick();Application.DoEvents();Assert(login.Calls==1,"Login launches cannot overlap");
                login.Pending.SetResult(null);Assert(Pump(()=>source.Calls==4)&&source.LastManual,"OAuth completion automatically refreshes usage as a refresh by hand");
                source.Complete();Assert(Pump(()=>popup.Visible&&loginMenu.Enabled),"Completed login restores popup and controls");
                timer.Stop();refresh.PerformClick();Assert(Pump(()=>source.Calls==5),"Warning update is requested");
                var high=ServiceUsage.Empty("Codex","");high.Source="オンライン";high.RecordedAt=DateTimeOffset.Now;high.Windows[0].Percent=95;high.Windows[0].ResetsAt=DateTimeOffset.Now.AddDays(1);
                var warningValues=new[]{ServiceUsage.Empty("Claude",""),high,ServiceUsage.Empty("Grok","")};
                source.Complete(warningValues);Assert(Pump(()=>refresh.Enabled)&&notices.Count==1&&notices[0].Contains("Codex"),"Fresh high usage delivers a Windows notification through the app boundary");
                var warningRow=Field<UsageRow[]>(popup,"rows")[1];
                Assert(warningRow.AccessibleDescription.Contains("残り5%")&&warningRow.Height>=180,"Warning text is accessible and has dedicated visible space");
                string snapshot=Field<string>(snapshots,"latest");
                Assert(snapshot.Contains("\"percent\":95")&&snapshot.Contains("残り5%")&&source.Calls==5,"Tray publishes the same usage and alert without a second provider fetch");
                timer.Stop();refresh.PerformClick();Assert(Pump(()=>source.Calls==6),"Repeated warning refresh is requested");
                high.RecordedAt=DateTimeOffset.Now;source.Complete(warningValues);Assert(Pump(()=>refresh.Enabled)&&notices.Count==1,"Manual refresh does not repeat the same warning notification");
                // The settings window takes the focus, so the usage window hides as it does when anything else is chosen; it is opened again for 更新.
                ApplySettings(context,v=>v.Notifications=NotificationMode.Off);popup.OpenAt(new Point(300,500));
                Assert(settings.LoadNotifications()==NotificationMode.Off,"Notification menu persists muted mode");
                timer.Stop();refresh.PerformClick();Assert(Pump(()=>source.Calls==7),"Muted update is requested");
                high.RecordedAt=DateTimeOffset.Now;high.Windows[0].Percent=100;source.Complete(warningValues);
                Assert(Pump(()=>refresh.Enabled)&&notices.Count==1&&warningRow.AccessibleDescription.Contains("上限"),"Mute suppresses delivery while preserving visible warnings");
                timer.Stop();
                var crowded=WidgetCards.Sample(DateTimeOffset.Now);foreach(var value in crowded){value.Source="オンライン";foreach(var window in value.Windows)window.Percent=100;}
                // Anchor to one monitor before resizing; cursor placement near another screen changes DPI.
                var crowdedArea=Screen.PrimaryScreen.WorkingArea;popup.Location=crowdedArea.Location;
                float crowdedScale=Math.Max(2f,crowdedArea.Height/400f);
                typeof(PopupForm).GetField("scale",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(popup,crowdedScale);popup.SetUsage(crowded);
                var content=Field<Panel>(popup,"content");
                Assert(popup.Height<=crowdedArea.Height&&content.AutoScrollMinSize.Height>content.ClientSize.Height,"Many warnings at high DPI stay within the monitor with scrolling (popup="+popup.Height+", content="+content.ClientSize.Height+", total="+content.AutoScrollMinSize.Height+", scale="+crowdedScale+")");
                var keyHandler=typeof(PopupForm).GetMethod("ProcessCmdKey",BindingFlags.Instance|BindingFlags.NonPublic);
                Func<Keys,bool> key=keys=>(bool)keyHandler.Invoke(popup,new object[]{new Message(),keys});
                Assert(key(Keys.End)&&Field<UsageRow[]>(popup,"rows").Last().Bottom<=content.ClientSize.Height,"End key makes the last warning reachable without a mouse");
                int scrolled=content.AutoScrollPosition.Y;popup.TickDisplay();
                Assert(content.AutoScrollPosition.Y==scrolled,"Display refresh preserves the warning scroll position");
                Assert(key(Keys.Home)&&content.AutoScrollPosition.Y==0,"Home key returns to the first warning");
                Assert(key(Keys.PageDown)&&content.AutoScrollPosition.Y<0&&key(Keys.PageUp)&&content.AutoScrollPosition.Y==0,"Page keys scroll the warning list from the focused header");
                refreshSignal.Set();Assert(Pump(()=>source.Calls==8)&&source.LastManual,"Obsidian refresh signal requests a tray refresh by hand");
                source.Complete();Assert(Pump(()=>refresh.Enabled),"Signaled refresh completes normally");
                context.ExitThread();Assert(popup.IsDisposed,"Exit releases popup and tray resources");context=null;
            }
            // Login requests from --login-<service> (Stream Deck, widget): before the app starts and while it runs.
            using(var showEvent=new EventWaitHandle(false,EventResetMode.AutoReset))
            using(var claudeEvent=new EventWaitHandle(false,EventResetMode.AutoReset))
            using(var codexEvent=new EventWaitHandle(false,EventResetMode.AutoReset))
            using(var grokEvent=new EventWaitHandle(false,EventResetMode.AutoReset))
            {
                string loginFixture=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"test-fixtures",Guid.NewGuid().ToString("N"));Directory.CreateDirectory(loginFixture);
                var loginSource=new FakeSource();var requested=new FakeLogin();
                claudeEvent.Set();
                var statusSnapshots=new SnapshotServer("AIUsageManager.UiTests.Status."+Guid.NewGuid().ToString("N"));
                Func<CancellationToken,Task<ProviderStatus[]>> statusPages=token=>Task.FromResult(new[]{new ProviderStatus{Company="Claude",Level=StatusLevel.Major,Detail="Claude Code"},new ProviderStatus{Company="OpenAI",Level=StatusLevel.Operational}});
                context=new TrayContext(false,showEvent,loginSource,new ThemeSettings(Path.Combine(loginFixture,"settings.ini")),requested,new[]{claudeEvent,codexEvent,grokEvent},text=>{},statusSnapshots,null,statusPages);
                Assert(Pump(()=>loginSource.Calls==1),"Tray started for a login still runs its first refresh");
                loginSource.Complete();
                Assert(Pump(()=>requested.Calls==1)&&requested.Service=="Claude","A login requested before the tray app starts runs for Claude once it is ready");
                var statusPopup=Field<PopupForm>(context,"popup");
                Assert(Pump(()=>statusPopup.AccessibleDescription=="Claude 障害（Claude Code）")&&Field<string>(statusSnapshots,"latest").Contains("\"title\":\"Claude 障害\""),"Refresh shows the outage line in the tray and shares it with Stream Deck");
                requested.Pending.SetResult(null);Assert(Pump(()=>loginSource.Calls==2),"Finished login refreshes usage");
                loginSource.Complete();Assert(Pump(()=>!Field<bool>(context,"loggingIn")),"Login state is released after the refresh");
                codexEvent.Set();
                Assert(Pump(()=>requested.Calls==2)&&requested.Service=="Codex","A login requested while the tray app runs goes to the requested service");
                context.ExitThread();context=null;statusSnapshots.Dispose();
            }
            // Waiting list: a session waiting for an answer shows in the tray, goes to Stream Deck and is announced.
            using(var waitingShow=new EventWaitHandle(false,EventResetMode.AutoReset))
            {
                string waitingFixture=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"test-fixtures",Guid.NewGuid().ToString("N"));Directory.CreateDirectory(waitingFixture);
                var waitingSnapshots=new SnapshotServer("AIUsageManager.UiTests.Waiting."+Guid.NewGuid().ToString("N"));
                var waitingSource=new FakeWaiting();var waitingNotices=new List<string>();
                context=new TrayContext(false,waitingShow,new FakeSource(),new ThemeSettings(Path.Combine(waitingFixture,"settings.ini")),new FakeLogin(),null,text=>{},waitingSnapshots,null,null,waitingSource,text=>waitingNotices.Add(text));
                Field<System.Windows.Forms.Timer>(context,"waitingTimer").Interval=50;
                var waitingPopup=Field<PopupForm>(context,"popup");
                var noStore=OpenSettings(context);bool offered=noStore.StartChoice.Visible;noStore.Close();Application.DoEvents();
                Assert(!offered,"A test run without its own sign-in store never reads or changes the real entry");
                var unreadable=new WaitingList{Unreadable=new[]{new WaitingUnreadable{Service="Codex",Reason="記録を読めません"}}};
                var finishedOnly=new WaitingList{Items=new[]{new WaitingItem{Key="Claude/x",Service="Claude",Place="P",App="claude",Reason=WaitReason.Finished,Since=DateTimeOffset.Now}}};
                Assert(PopupForm.WaitingHeading(unreadable)=="対応待ちを確認できません"&&PopupForm.WaitingHeading(finishedOnly)=="対応待ちなし","The tray never says 対応待ちなし when a record could not be read");
                Assert(Pump(()=>waitingPopup.WaitingText.Contains("Claude")&&waitingPopup.WaitingText.Contains("質問")&&waitingPopup.WaitingText.Contains("4分")),"Waiting sessions are listed in the tray with their reason and time");
                Assert(Pump(()=>{string latest=Field<string>(waitingSnapshots,"latest");return latest!=null&&latest.Contains("\"waiting\":{")&&latest.Contains("\"reason\":\"question\"");}),"The waiting list is shared with Stream Deck");
                Assert(Pump(()=>waitingNotices.Count==1)&&waitingNotices[0].Contains("が質問の答えを4分待っています"),"A wait longer than 3 minutes is announced once");
                ApplySettings(context,v=>v.Waiting=WaitingNoticeMode.Off);
                waitingSource.Since=DateTimeOffset.Now.AddMinutes(-20);waitingSource.Id="s2";
                Assert(Pump(()=>waitingPopup.WaitingText.Contains("20分"))&&waitingNotices.Count==1,"Choosing 通知しない stops waiting notifications");
                Assert(new ThemeSettings(Path.Combine(waitingFixture,"settings.ini")).LoadWaiting()==WaitingNoticeMode.Off,"The waiting notice choice is saved");
                context.ExitThread();context=null;waitingSnapshots.Dispose();
            }
            // Antigravity: a fourth row that follows the others and never holds them back.
            using(var agyShow=new EventWaitHandle(false,EventResetMode.AutoReset))
            {
                string agyFixture=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"test-fixtures",Guid.NewGuid().ToString("N"));Directory.CreateDirectory(agyFixture);
                var agySnapshots=new SnapshotServer("AIUsageManager.UiTests.Agy."+Guid.NewGuid().ToString("N"));
                var agySource=new FakeSource();var agyNotices=new List<string>();var agyByHand=new List<bool>();var agyPending=new TaskCompletionSource<ServiceUsage>();
                var quota=new ServiceUsage{Name="Antigravity",Plan="",Source="オンライン",RecordedAt=DateTimeOffset.Now};
                foreach(string group in new[]{"Gemini","Claude・GPT"}){quota.Windows.Add(UsageWindow.Grouped(UsageSpan.FiveHour,group,0,null));quota.Windows.Add(UsageWindow.Grouped(UsageSpan.Week,group,96,DateTimeOffset.Now.AddDays(2)));}
                using(var agyRow=new UsageRow{Width=388,Height=160})using(var image=new Bitmap(388,160)) {
                    agyRow.Usage=quota;agyRow.DrawToBitmap(image,new Rectangle(0,0,388,160));
                    Assert(UsageRow.GroupExtra(quota)==44&&UsageRow.GroupExtra(ServiceUsage.Empty("Claude",""))==0&&UsageRow.Caption(quota.Windows[1],2)=="週"&&agyRow.AccessibleName.Contains("週（Gemini） 96%")&&agyRow.AccessibleName.Contains("5時間（Claude・GPT） 0% 未使用"),"A row with two model groups paints one line for each and names all its windows");
                }
                context=new TrayContext(false,agyShow,agySource,new ThemeSettings(Path.Combine(agyFixture,"settings.ini")),new FakeLogin(),null,text=>agyNotices.Add(text),agySnapshots,null,antigravitySource:(token,byHand)=>{agyByHand.Add(byHand);return agyPending.Task;});
                var agyPopup=Field<PopupForm>(context,"popup");var agyRefresh=Field<Button>(agyPopup,"refresh");var agyUpdate=Field<ContextMenuStrip>(context,"menu").Items[1];
                Func<UsageRow[]> agyRows=()=>Field<UsageRow[]>(agyPopup,"rows");
                Func<ServiceUsage[]> three=()=>{var value=ServiceUsage.Empty("Codex","");value.Windows[0].Percent=41;return new[]{ServiceUsage.Empty("Claude",""),value,ServiceUsage.Empty("Grok","")};};
                Assert(Pump(()=>agySource.Calls==1),"Tray with Antigravity starts its first refresh");
                agySource.Complete(three());
                Assert(Pump(()=>agyRows()[1].AccessibleName.Contains("41%")&&Field<string>(agySnapshots,"latest").Contains("41"))&&agyRows().Length==3&&!agyRefresh.Enabled,"The other services are shown and shared while Antigravity is still being read");
                agyPending.SetResult(quota);
                Assert(Pump(()=>agyRefresh.Enabled)&&agyRows().Length==4&&agyRows()[3].AccessibleName.StartsWith("Antigravity")&&agyRows()[3].Top>=agyRows()[2].Bottom&&!agyByHand[0],"Antigravity follows as a fourth row");
                Assert(agyNotices.Count==1&&agyNotices[0].Contains("Antigravity")&&agyRows()[3].AccessibleDescription.Contains("週（Claude・GPT）：使用量96%"),"High Antigravity usage is announced and shown");
                Assert(Field<string>(agySnapshots,"latest").Contains("\"antigravity\":{")&&Field<string>(agySnapshots,"latest").Contains("\"group\":\"Gemini\""),"Antigravity is shared with Stream Deck once it has been read");
                var agyTask=new TaskCompletionSource<ServiceUsage>();agyTask.SetException(new InvalidOperationException("x"));agyPending=agyTask;
                agyUpdate.PerformClick();Assert(Pump(()=>agySource.Calls==2)&&agyByHand[1],"Refresh by hand also reads Antigravity by hand");
                agySource.Complete(three());Assert(Pump(()=>agyRefresh.Enabled)&&agyRows().Length==4&&agyRows()[1].AccessibleName.Contains("41%"),"A problem with Antigravity leaves every row as it was");
                agyPending=new TaskCompletionSource<ServiceUsage>();agyPending.SetResult(null);
                agyUpdate.PerformClick();Assert(Pump(()=>agySource.Calls==3),"Third refresh with Antigravity starts");
                agySource.Complete(three());Assert(Pump(()=>agyRefresh.Enabled)&&agyRows().Length==3&&!Field<string>(agySnapshots,"latest").Contains("antigravity")&&agyPopup.Height<=Screen.FromControl(agyPopup).WorkingArea.Height,"The row goes away when the Antigravity CLI is removed");
                context.ExitThread();context=null;agySnapshots.Dispose();
            }
            // Starting at sign-in: the settings window shows and changes the entry, which starts this app in the background.
            using(var startupShow=new EventWaitHandle(false,EventResetMode.AutoReset))
            {
                string startupFixture=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"test-fixtures",Guid.NewGuid().ToString("N"));Directory.CreateDirectory(startupFixture);
                var startup=new FakeStartup();
                context=new TrayContext(false,startupShow,new FakeSource(),new ThemeSettings(Path.Combine(startupFixture,"settings.ini")),new FakeLogin(),null,text=>{},null,null,null,null,null,startup);
                var startupWindow=OpenSettings(context);
                Assert(startupWindow.StartChoice.Text=="Windowsのサインイン時に起動"&&startupWindow.StartChoice.Visible&&!startupWindow.StartChoice.Checked,"The settings window offers starting at sign-in, off at first");
                startupWindow.Close();Application.DoEvents();
                ApplySettings(context,v=>v.StartAtSignIn=true);
                Assert(startup.Value==StartAtSignIn.Command(Application.ExecutablePath),"Turning it on adds an entry that starts this app in the background");
                ApplySettings(context,v=>v.StartAtSignIn=false);
                Assert(startup.Value==null,"Turning it off removes the entry");
                startup.Value=StartAtSignIn.Command(Application.ExecutablePath);
                startupWindow=OpenSettings(context);bool shownOn=startupWindow.StartChoice.Checked;startupWindow.Close();Application.DoEvents();
                Assert(shownOn,"The settings window shows an entry added outside the app when it opens");
                startup.Fail=true;var failed=ApplySettings(context,v=>v.StartAtSignIn=false);
                Assert(failed.StartChecked&&startup.Value==StartAtSignIn.Command(Application.ExecutablePath),"A change that cannot be saved leaves the shown state as it is");
                Assert(failed.Status==StartAtSignIn.CouldNotChange,"A change that cannot be saved is reported in the settings window");
                context.ExitThread();context=null;
            }
            Console.WriteLine("RESULT "+passed+" UI checks passed");return 0;
        }
        catch(Exception e){Console.WriteLine("FAIL UI check: "+e.Message);return 1;}
        finally{if(context!=null)context.ExitThread();}
    }
}
