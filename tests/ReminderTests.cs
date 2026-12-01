using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using AIUsageManager;

internal static partial class Tests
{
    // A file in this repository: from AIUSAGEMANAGER_REPO_ROOT, which build.ps1 sets (a worktree's tests are built under
    // the main checkout's build folder), otherwise by going up from the folder Tests.exe runs in (build\ or build\widget-core\).
    static string RepoFile(string relative)
    {
        string repo = Environment.GetEnvironmentVariable("AIUSAGEMANAGER_REPO_ROOT");
        if (!string.IsNullOrEmpty(repo) && File.Exists(Path.Combine(repo, relative))) return Path.Combine(repo, relative);
        string dir = AppDomain.CurrentDomain.BaseDirectory;
        while (!string.IsNullOrEmpty(dir))
        {
            string candidate = Path.Combine(dir, relative);
            if (File.Exists(candidate)) return candidate;
            dir = Path.GetDirectoryName(dir.TrimEnd('\\', '/'));
        }
        throw new FileNotFoundException(relative);
    }

    static void RunReminderTests()
    {
        Check("Reminder list sample parses to the expected items", () => {
            var items = ReminderList.Parse(File.ReadAllText(RepoFile(@"tests\data\reminder-list-sample.txt"), new UTF8Encoding(false)));
            var expected = (object[])new JavaScriptSerializer().DeserializeObject(File.ReadAllText(RepoFile(@"tests\data\reminder-list-expected.json"), new UTF8Encoding(false)));
            Assert(items.Count == expected.Length);
            for (int i = 0; i < items.Count; i++)
            {
                var e = (Dictionary<string, object>)expected[i];
                Assert(items[i].Line == (string)e["line"] && items[i].Time == (string)e["time"] && items[i].Text == (string)e["text"]);
            }
        });
        Check("Reminder settings keys are read and are null when missing", () => {
            var s = NowDoingSettings.Parse("now_doing_reminder=python r.py\nnow_doing_done=python d.py\n");
            Assert(s.Reminder == "python r.py" && s.Done == "python d.py");
            var none = NowDoingSettings.Parse("");
            Assert(none.Reminder == null && none.Done == null);
        });
        Check("Obsidian link escapes the whole diary path", () =>
            Assert(ReminderNote.ObsidianLink(@"C:\My Notes\#1 & 日誌.md") == "obsidian://open?path=C%3A%5CMy%20Notes%5C%231%20%26%20%E6%97%A5%E8%AA%8C.md"));
        Check("着手 is written as two lines with 📝 着手:", () =>
            Assert(ReminderNote.StartEntry(new DateTime(2026, 12, 1, 13, 20, 0), "🎯 資料を作る").SequenceEqual(new[] { "[13:20]", "📝 着手: 🎯 資料を作る" })));
        Check("An item is due from its own minute on", () => {
            var item = new ReminderItem { Line = "08:00 x", Time = "08:00", Text = "x" };
            Assert(!ReminderList.IsDue(item, new DateTime(2026, 12, 1, 7, 59, 59)) && ReminderList.IsDue(item, new DateTime(2026, 12, 1, 8, 0, 0)));
            Assert(!ReminderList.IsDue(new ReminderItem { Line = "x", Text = "x" }, new DateTime(2026, 12, 1, 23, 0, 0)));
        });
        RunReminderActionTests();
    }

    // The まだのこと window's actions with real files: this test program stands in for the scripts and prints the
    // arguments it was given (`--child args`, see NowDoingActionTests).
    static void RunReminderActionTests()
    {
        string self = Assembly.GetExecutingAssembly().Location;
        string temp = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "reminder-action-test");
        Directory.CreateDirectory(temp);
        string note = Path.Combine(temp, "2026-12-01.md");
        File.WriteAllText(note, "# 2026-12-01\n\n## 📝 日中ログ\n\n## 終わり\n", new UTF8Encoding(false));
        Func<DateTime> now = () => new DateTime(2026, 12, 1, 10, 0, 0);
        string echo = NowDoingCommand.Quote(self) + " --child args";
        string ini = "now_doing_note=" + Path.Combine(temp, "{yyyy-MM-dd}.md") + "\nnow_doing_workdir=" + temp + "\nnow_doing_reminder=" + echo + "\nnow_doing_done=" + echo + "\n";
        string backup = Path.Combine(temp, "backup.md");
        var json = new JavaScriptSerializer();
        Check("Reminder actions pass --note and --item as single arguments", () => {
            ReminderActions a = ReminderForm.Build(NowDoingSettings.Parse(ini), backup, temp, now);
            NowDoingScriptResult r = a.Done(note, "08:00 🎯 \"a b\" & %PATH%").Result;
            Assert(r.Ok && r.Output == json.Serialize(new[] { "--note", note, "--item", "08:00 🎯 \"a b\" & %PATH%" }));
        });
        Check("Reminder list runs the script with --note for today's diary", () => {
            ReminderListing l = ReminderForm.Build(NowDoingSettings.Parse(ini), backup, temp, now).List(CancellationToken.None).Result;
            Assert(l.Failure == NowDoingFailure.None && l.Note == note && l.Date.Date == new DateTime(2026, 12, 1));
            Assert(l.Result != null && l.Result.Ok && l.Result.Output == json.Serialize(new[] { "--note", note }) && l.Items.Count == 1);
        });
        Check("Reminder list does not run the script when today's diary is missing", () => {
            ReminderListing l = ReminderForm.Build(NowDoingSettings.Parse(ini), backup, temp, () => new DateTime(2026, 12, 2, 10, 0, 0)).List(CancellationToken.None).Result;
            Assert(l.Failure == NowDoingFailure.NoNote && l.Result == null && l.Note == Path.Combine(temp, "2026-12-02.md") && l.Items.Count == 0);
        });
        Check("Without now_doing_reminder there is no list and a problem to show; without now_doing_done no 済み", () => {
            ReminderActions a = ReminderForm.Build(NowDoingSettings.Parse("now_doing_note=" + Path.Combine(temp, "{yyyy-MM-dd}.md") + "\n"), backup, temp, now);
            Assert(a.List == null && a.Problem == ReminderNote.MissingList && a.Done == null && a.Start != null);
        });
        Check("着手 writes [HH:MM] and 📝 着手: to today's 日中ログ", () => {
            ReminderActions a = ReminderForm.Build(NowDoingSettings.Parse(ini), backup, temp, now);
            Assert(a.Start("🎯 資料を作る") == NowDoingFailure.None);
            Assert(File.ReadAllText(note, Encoding.UTF8).Contains("## 📝 日中ログ\n\n[10:00]\n📝 着手: 🎯 資料を作る\n"));
        });
    }
}
