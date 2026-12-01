using System;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Runtime.Versioning;
using System.Security.Principal;
using System.Threading;
using System.Windows.Forms;
using System.IO;
using System.Text;

[assembly: AssemblyTitle("AI Usage Manager")]
[assembly: AssemblyDescription("Windows tray usage monitor for Claude, Codex and Grok")]
[assembly: AssemblyVersion("1.1.0.0")]
[assembly: AssemblyFileVersion("1.1.0.0")]
[assembly: AssemblyProduct("AI Usage Manager")]
[assembly: AssemblyCopyright("Copyright (c) 2026 AI Usage Manager contributors")]
[assembly: TargetFramework(".NETFramework,Version=v4.8")]

namespace AIUsageManager
{
    internal static class Program
    {
        // --login-claude / --login-codex / --login-grok start that service's official login.
        internal static string LoginService(string[] args)
        {
            if(args==null||args.Length!=1)return null;
            switch(args[0]) { case "--login-claude": return "Claude"; case "--login-codex": return "Codex"; case "--login-grok": return "Grok"; default: return null; }
        }
        // A second start opens the running app's window, except for a login, a refresh, or a start in the background
        // (at sign-in, or from the Stream Deck plugin when Stream Deck starts).
        internal static bool ShowsRunningApp(string[] args)
        {
            if(LoginService(args)!=null)return false;
            return !(args!=null&&args.Length==1&&(args[0]=="--refresh"||args[0]==StartAtSignIn.Argument));
        }
        // The widget fetches with --widget-data every 5 minutes and with --widget-refresh when 更新 is pressed on it.
        // Returns whether the fetch is one by hand, or null when the arguments are not a widget fetch.
        internal static bool? WidgetFetch(string[] args)
        {
            if(args==null||args.Length!=1)return null;
            if(args[0]=="--widget-data")return false;
            if(args[0]=="--widget-refresh")return true;
            return null;
        }
        [STAThread]
        static void Main(string[] args)
        {
            // The いまやってること window is its own short process: it neither needs nor touches the tray app.
            if(args.Length==1&&(args[0]==NowDoingNote.Argument||args[0]==NowDoingNote.TapArgument)) {NowDoingForm.Run(args[0]==NowDoingNote.TapArgument);return;}
            // The まだのこと window (the tray menu, or the Stream Deck リマインダー key's long press with the diary).
            if(args.Length==1&&(args[0]==ReminderNote.Argument||args[0]==ReminderNote.NoteArgument)) {ReminderForm.Run(args[0]==ReminderNote.NoteArgument);return;}
            if(args.Length==1&&args[0]=="--obsidian-data") {
                string json=UsageSnapshot.Disconnected();
                try {json=SnapshotClient.ReadAsync(SnapshotServer.CurrentName()).GetAwaiter().GetResult();}catch { }
                using(var output=new StreamWriter(Console.OpenStandardOutput(),new UTF8Encoding(false)))output.Write(json);
                return;
            }
            // This path is an anonymous-pipe worker, independent of the visible tray instance.
            bool? widgetByHand=WidgetFetch(args);
            if(widgetByHand.HasValue||(args.Length==1&&args[0]=="--widget-sample"))
            {
                ServiceUsage[] values=WidgetCards.Unavailable();
                try {
                    ServicePointManager.SecurityProtocol=SecurityProtocolType.Tls12;
                    if(args[0]=="--widget-sample")values=WidgetCards.Sample(DateTimeOffset.Now);
                    else using(var cancellation=new CancellationTokenSource(TimeSpan.FromSeconds(25)))using(var http=UsageService.CreateHttpClient())
                        values=new UsageService(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),http).FetchAllAsync(cancellation.Token,widgetByHand==true).GetAwaiter().GetResult();
                    using(var output=new StreamWriter(Console.OpenStandardOutput(),new UTF8Encoding(false)))output.Write(WidgetCards.Create(values,DateTimeOffset.Now));
                } catch { Environment.ExitCode=1; }
                return;
            }
            Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
            ServicePointManager.SecurityProtocol=SecurityProtocolType.Tls12;
            string user;
            using(var identity=WindowsIdentity.GetCurrent())user=identity.User.Value;
            bool created;
            using(var mutex=new Mutex(true,"Local\\AIUsageManager.Instance."+user,out created))
            using(var signal=new EventWaitHandle(false,EventResetMode.AutoReset,"Local\\AIUsageManager.Show."+user))
            using(var claudeLogin=new EventWaitHandle(false,EventResetMode.AutoReset,"Local\\AIUsageManager.Login.Claude."+user))
            using(var codexLogin=new EventWaitHandle(false,EventResetMode.AutoReset,"Local\\AIUsageManager.Login.Codex."+user))
            using(var grokLogin=new EventWaitHandle(false,EventResetMode.AutoReset,"Local\\AIUsageManager.Login.Grok."+user))
            using(var refreshSignal=new EventWaitHandle(false,EventResetMode.AutoReset,"Local\\AIUsageManager.Refresh."+user))
            {
                // A second instance only signals the running one; the first instance picks the signal up after start.
                string login=LoginService(args);
                if(login=="Claude")claudeLogin.Set();else if(login=="Codex")codexLogin.Set();else if(login=="Grok")grokLogin.Set();
                bool refresh=args.Length==1&&args[0]=="--refresh";
                if(!created){if(refresh)refreshSignal.Set();else if(ShowsRunningApp(args))signal.Set();return;}
                AppLocation.Save(AppLocation.DefaultPath(),Application.ExecutablePath);
                // The いまやってること settings the tray app uses (shortcut key, AI done lines) are read once at start.
                NowDoingSettings nowDoing=NowDoingSettings.Load(System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"settings.ini"));
                try {using(var snapshots=new SnapshotServer(SnapshotServer.CurrentName()))Application.Run(new TrayContext(args.Contains("--show"),signal,null,ThemeSettings.Default(),new LoginLauncher(),new[]{claudeLogin,codexLogin,grokLogin},null,snapshots,refreshSignal,nowDoingHotkey:nowDoing.Hotkey,nowDoing:nowDoing));}
                finally {mutex.ReleaseMutex();}
            }
        }
    }
}
