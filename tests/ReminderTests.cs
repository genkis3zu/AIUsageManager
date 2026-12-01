using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;
using AIUsageManager;

internal static partial class Tests
{
    // A file in this repository, found by going up from the folder Tests.exe runs in (build\ or build\widget-core\).
    static string RepoFile(string relative)
    {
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
    }
}
