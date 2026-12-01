using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;
using AIUsageManager;

internal static partial class Tests
{
    // The last いまやってること record the tray app reads from today's diary for the Stream Deck key.
    static void RunNowDoingCurrentTests()
    {
        string temp = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "now-doing-current-test");
        Directory.CreateDirectory(temp);
        var settings = NowDoingSettings.Parse("now_doing_note=" + Path.Combine(temp, "{yyyy-MM-dd}.md") + "\n");
        var now = new DateTime(2026, 12, 1, 15, 0, 0);
        string note = Path.Combine(temp, "2026-12-01.md");
        File.Delete(Path.Combine(temp, "2026-12-02.md"));
        Action<string> diary = body => File.WriteAllText(note, "# 2026-12-01\n\n## 📝 日中ログ\n\n" + body + "\n## 終わり\n", new UTF8Encoding(false));
        Check("The last record is the latest start time, the later one in the file on a tie", () => {
            diary("[09:00]\n📝 朝\n\n[14:05]\n📝 見積の表を直している\n\n[11:00]\n📝 昼\n\n[14:05]\n📝 同じ時刻のあと\n");
            NowDoingLast last = NowDoingCurrent.Read(settings, now, null);
            Assert(last != null && !last.None && last.Time == "14:05" && last.Text == "同じ時刻のあと" && last.Day == now.Date);
            Assert(last.At == new DateTimeOffset(new DateTime(2026, 12, 1, 14, 5, 0)));
        });
        Check("A range record counts by its start time and 🤖 lines are not records", () => {
            diary("[10:00-10:30]\n📝 範囲\n\n[16:00]\n🤖 Claude 完了: 作業\n");
            NowDoingLast last = NowDoingCurrent.Read(settings, now, null);
            Assert(last.Time == "10:00" && last.Text == "範囲");
        });
        Check("No records or no diary yet is 今日はまだ", () => {
            diary("");
            NowDoingLast empty = NowDoingCurrent.Read(settings, now, null);
            Assert(empty != null && empty.None && empty.Day == now.Date);
            NowDoingLast missing = NowDoingCurrent.Read(settings, new DateTime(2026, 12, 2, 8, 0, 0), null);
            Assert(missing != null && missing.None && missing.Day == new DateTime(2026, 12, 2));
        });
        Check("A record with full-width digits in its time is skipped, never thrown on", () => {
            diary("[09:00]\n📝 朝\n\n[１４:０５]\n📝 全角の時刻\n");
            NowDoingLast last = NowDoingCurrent.Read(settings, now, null);
            Assert(last != null && !last.None && last.Time == "09:00" && last.Text == "朝");
            diary("[２３:００]\n📝 全角だけ\n");
            NowDoingLast only = NowDoingCurrent.Read(settings, now, null);
            Assert(only != null && only.None);
        });
        Check("Without now_doing_note nothing is shown", () => Assert(NowDoingCurrent.Read(NowDoingSettings.Parse(""), now, null) == null));
        Check("A busy diary keeps today's previous result, not yesterday's", () => {
            diary("[09:00]\n📝 朝\n");
            NowDoingLast today = NowDoingCurrent.Read(settings, now, null);
            var yesterday = new NowDoingLast { Time = "23:00", Text = "昨日", Day = now.Date.AddDays(-1) };
            using (new FileStream(note, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                Assert(ReferenceEquals(NowDoingCurrent.Read(settings, now, today), today));
                Assert(NowDoingCurrent.Read(settings, now, yesterday) == null);
            }
        });
        Check("Record text is cleaned and cut at 100 characters without splitting an emoji", () => {
            Assert(NowDoingCurrent.Clean("  a\tb\u0001c  ") == "a b c");
            Assert(NowDoingCurrent.Clean(new string('a', 120)) == new string('a', 100));
            Assert(NowDoingCurrent.Clean(new string('a', 99) + "🎯b") == new string('a', 99));
        });
        Check("The snapshot carries nowDoing as time, text and at, or none", () => {
            var at = new DateTimeOffset(2026, 12, 1, 14, 5, 0, TimeSpan.FromHours(9));
            var record = new NowDoingLast { Time = "14:05", Text = "見積の表を直している", At = at, Day = new DateTime(2026, 12, 1) };
            var json = new JavaScriptSerializer();
            var root = (Dictionary<string, object>)json.DeserializeObject(UsageSnapshot.Create(new ServiceUsage[0], DateTimeOffset.Now, false, null, null, record));
            var current = (Dictionary<string, object>)root["nowDoing"];
            Assert((int)root["schemaVersion"] == 2 && current.Count == 3 && (string)current["time"] == "14:05" && (string)current["text"] == "見積の表を直している");
            Assert(DateTimeOffset.Parse((string)current["at"]) == at);
            var none = (Dictionary<string, object>)json.DeserializeObject(UsageSnapshot.Create(new ServiceUsage[0], DateTimeOffset.Now, false, null, null, new NowDoingLast { None = true, Day = new DateTime(2026, 12, 1) }));
            var mark = (Dictionary<string, object>)none["nowDoing"];
            Assert(mark.Count == 1 && (bool)mark["none"]);
            Assert(!UsageSnapshot.Create(new ServiceUsage[0], DateTimeOffset.Now, false, null, null, null).Contains("nowDoing"));
            Assert(!UsageSnapshot.Create(new ServiceUsage[0], DateTimeOffset.Now, false, null, null).Contains("nowDoing"));
        });
    }
}
