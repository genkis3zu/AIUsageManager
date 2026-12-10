using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AIUsageManager;

internal static partial class Tests
{
    // The answer of `agy usage --json` (agy 1.5.27), with made-up values.
    static string AgyBucket(string window, string rest) { return "{'id':'x','name':'x','window':'" + window + "'" + rest + "}"; }
    static string AgyGroup(string name, params string[] buckets) { return "{'name':'" + name + "','description':'x','buckets':[" + string.Join(",", buckets) + "]}"; }
    static string Agy(params string[] groups)
    {
        return J("{'conversation_id':'','status':'SUCCESS','response':'x','num_turns':0,'command':{'name':'usage','data':{'description':'x','groups':[" + string.Join(",", groups) + "]}}}");
    }
    static string AgySample()
    {
        return Agy(
            AgyGroup("Gemini Models", AgyBucket("weekly", ",'remaining_fraction':0.6048268914222717,'reset_time':'2026-10-12T22:01:55Z'"), AgyBucket("5h", ",'remaining_fraction':0.25,'reset_time':'2026-10-10T13:00:00Z'")),
            AgyGroup("Claude and GPT models", AgyBucket("weekly", ",'remaining_fraction':1"), AgyBucket("5h", ",'remaining_fraction':1")));
    }
    sealed class FakeAgy
    {
        public int Calls;
        public string Path = @"C:\tools\agy.exe";
        public DateTimeOffset Now = T;
        public bool Throw;
        public NowDoingScriptResult Result = new NowDoingScriptResult { Ok = true, Output = AgySample() };
        public readonly AntigravityUsage Usage;
        public FakeAgy()
        {
            Usage = new AntigravityUsage(() => Path, (path, cancel) => {
                Calls++;
                if (Throw) throw new InvalidOperationException("sensitive-cli-error");
                return Task.FromResult(Result);
            }, () => Now);
        }
        public ServiceUsage Fetch(bool manual) { return Usage.FetchAsync(CancellationToken.None, manual).GetAwaiter().GetResult(); }
    }
    static void RunAntigravityTests()
    {
        Check("Antigravity shows each group's 5-hour and weekly windows as used percentages", () => {
            var r = AntigravityUsage.Parse(AgySample(), T);
            Assert(Labels(r) == "5時間（Gemini）|週（Gemini）|5時間（Claude・GPT）|週（Claude・GPT）");
            Assert(r.Windows.Select(w => w.Percent).SequenceEqual(new double?[] { 75, 39.52, 0, 0 }));
            Assert(r.Windows.Select(w => w.Group).SequenceEqual(new[] { "Gemini", "Gemini", "Claude・GPT", "Claude・GPT" }));
            Assert(r.Windows.Select(w => w.SpanLabel).SequenceEqual(new[] { "5時間", "週", "5時間", "週" }));
            Assert(r.Windows[0].ResetsAt == DateTimeOffset.Parse("2026-10-10T13:00:00Z") && r.Windows[1].ResetsAt == DateTimeOffset.Parse("2026-10-12T22:01:55Z") && !r.Windows[2].ResetsAt.HasValue);
            Assert(r.Name == "Antigravity" && r.Plan == "" && r.Source == "オンライン" && r.Status == "" && r.RecordedAt == T && !r.NeedsLogin);
        });
        Check("Antigravity exhausted quota is 100 percent used", () => {
            var r = AntigravityUsage.Parse(Agy(AgyGroup("Gemini Models", AgyBucket("weekly", ",'remaining_fraction':0"))), T);
            Assert(r.Windows.Single().Percent == 100);
        });
        Check("Antigravity window without a usable remaining fraction is unknown, not 0 or 100 percent", () => {
            foreach (string rest in new[] { "", ",'remaining_fraction':null", ",'remaining_fraction':'0.5'", ",'remaining_fraction':-0.1", ",'remaining_fraction':1.5" })
            {
                var r = AntigravityUsage.Parse(Agy(AgyGroup("Gemini Models", AgyBucket("weekly", rest), AgyBucket("5h", ",'remaining_fraction':0.5"))), T);
                Assert(Labels(r) == "5時間（Gemini）|週（Gemini）" && r.Windows[0].Percent == 50 && !r.Windows[1].Percent.HasValue);
            }
        });
        Check("Antigravity answers without any usable window give nothing", () => {
            foreach (string json in new[] { null, "", "not json", "[]", "{}", J("{'status':'ERROR','error':'sensitive'}"), AgySample().Replace("SUCCESS", "ERROR"), Agy(), Agy("null"), Agy(AgyGroup("Gemini Models")),
                Agy(AgyGroup("Gemini Models", "null", "5")), Agy(AgyGroup("Gemini Models", AgyBucket("weekly", ""))), J("{'status':'SUCCESS','command':{'data':{'groups':{}}}}") })
                Assert(AntigravityUsage.Parse(json, T) == null);
        });
        Check("Antigravity skips unknown windows and repeated groups, and cleans new group names", () => {
            string half = ",'remaining_fraction':0.5", full = ",'remaining_fraction':1";
            var r = AntigravityUsage.Parse(Agy(
                AgyGroup("Gemini Models", AgyBucket("monthly", half), AgyBucket("weekly", half), AgyBucket("weekly", full)),
                AgyGroup("GEMINI models", AgyBucket("weekly", full)),
                AgyGroup("New <b>Things</b> Models", AgyBucket("weekly", half)),
                AgyGroup("日本語", AgyBucket("weekly", half))), T);
            Assert(Labels(r) == "週（Gemini）|週（New bThingsb）" && r.Windows[0].Percent == 50);
            var many = AntigravityUsage.Parse(Agy(Enumerable.Range(1, 9).Select(i => AgyGroup("G" + i, AgyBucket("weekly", half))).ToArray()), T);
            Assert(many.Windows.Count == 4);
        });
        Check("Antigravity CLI is found in its installer's folder or an absolute PATH entry only", () => {
            var root = Fixture(); var bin = Path.Combine(root, "agy", "bin"); Directory.CreateDirectory(bin);
            Assert(AntigravityUsage.Find(root, null) == null);
            File.WriteAllText(Path.Combine(bin, "agy.exe"), "fixture");
            Assert(AntigravityUsage.Find(root, null) == Path.Combine(bin, "agy.exe"));
            var other = Fixture(); var tools = Path.Combine(other, "tools"); Directory.CreateDirectory(tools);
            File.WriteAllText(Path.Combine(tools, "agy.cmd"), "must not execute a shell");
            Assert(AntigravityUsage.Find(other, tools) == null);
            File.WriteAllText(Path.Combine(tools, "agy.exe"), "fixture");
            Assert(AntigravityUsage.Find(other, "relative;.;C:relative;\"" + tools + "\"") == Path.Combine(tools, "agy.exe"));
        });
        Check("Antigravity CLI runs only the fixed usage command and leaves no log", () =>
            Assert(string.Join(" ", AntigravityUsage.Arguments) == "--log-file NUL usage --json"));
        Check("Antigravity row is absent without the CLI and follows installing or removing it", () => {
            var agy = new FakeAgy { Path = null };
            Assert(agy.Fetch(false) == null && agy.Calls == 0);
            agy.Path = @"C:\tools\agy.exe"; Assert(agy.Fetch(false).HasData && agy.Calls == 1);
            agy.Path = null; agy.Now = T.AddMinutes(10); Assert(agy.Fetch(false) == null && agy.Calls == 1);
        });
        Check("Antigravity CLI runs about every ten minutes, or three minutes after a refresh by hand", () => {
            var agy = new FakeAgy(); agy.Fetch(false);
            agy.Now = T.AddMinutes(5); Assert(agy.Fetch(false).RecordedAt == T && agy.Calls == 1);
            agy.Now = T.AddMinutes(10); Assert(agy.Fetch(false).RecordedAt == T.AddMinutes(10) && agy.Calls == 2);
            agy.Now = T.AddMinutes(12); agy.Fetch(true); Assert(agy.Calls == 2);
            agy.Now = T.AddMinutes(13); agy.Fetch(true); Assert(agy.Calls == 3);
            // The clock set back must not stop the fetches.
            agy.Now = T.AddHours(-5); agy.Fetch(false); Assert(agy.Calls == 4);
        });
        Check("Antigravity failure keeps the last values with their time and says so", () => {
            var agy = new FakeAgy(); agy.Fetch(false);
            agy.Result = new NowDoingScriptResult { Reason = "sensitive-cli-error" }; agy.Now = T.AddMinutes(10);
            var r = agy.Fetch(false);
            Assert(agy.Calls == 2 && r.Windows[0].Percent == 75 && r.RecordedAt == T && r.Status == "取得できません・前回の値を表示");
            agy.Now = T.AddMinutes(11); Assert(agy.Fetch(false).Status != "" && agy.Calls == 2);
            // After a failure a refresh by hand runs the CLI at once.
            agy.Result = new NowDoingScriptResult { Ok = true, Output = AgySample() };
            r = agy.Fetch(true);
            Assert(agy.Calls == 3 && r.Status == "" && r.RecordedAt == T.AddMinutes(11));
        });
        Check("Antigravity failure before any value says what to check and never shows the CLI's text", () => {
            foreach (var agy in new[] { new FakeAgy { Throw = true }, new FakeAgy { Result = new NowDoingScriptResult { Reason = "sensitive-cli-error" } }, new FakeAgy { Result = new NowDoingScriptResult { Ok = true, Output = "sensitive-cli-error" } } })
            {
                var r = agy.Fetch(false);
                Assert(r.Name == "Antigravity" && !r.HasData && !r.NeedsLogin && r.Plan == "" && r.Status == "取得できません・ターミナルで agy usage を確認");
            }
        });
        Check("Antigravity unused window says so instead of an unknown reset time", () => {
            Assert(UsageText.Reset(UsageWindow.Grouped(UsageSpan.Week, "Gemini", 0, null), T) == "未使用");
            Assert(UsageText.Reset(UsageWindow.Grouped(UsageSpan.Week, "Gemini", 5, null), T) == "リセット時刻不明" && UsageText.Reset(UsageWindow.Grouped(UsageSpan.Week, "Gemini", null, null), T) == "リセット時刻不明");
            Assert(UsageText.Reset(UsageWindow.Week(0, null), T) == "リセット時刻不明");
        });
        Check("Antigravity high usage is announced under its group's name", () => {
            var value = AntigravityUsage.Parse(Agy(AgyGroup("Gemini Models", AgyBucket("weekly", ",'remaining_fraction':0.04,'reset_time':'2026-10-12T22:01:55Z'"))), T);
            var notices = new UsageAlerts().Observe(new[] { value }, T, NotificationMode.All);
            var all = AntigravityUsage.Parse(AgySample(), T); new UsageAlerts().Observe(new[] { all }, T, NotificationMode.All);
            Assert(UsageAlerts.ForDisplay(all, T).Length == 0 && all.Windows.All(w => w.Pace == null));
            Assert(notices.Length == 1 && notices[0].Service == "Antigravity" && notices[0].Threshold == 95 && notices[0].Text.Contains("週（Gemini）"));
        });
        Check("Antigravity goes to the plugins beside the three services they require", () => {
            var value = AntigravityUsage.Parse(AgySample(), T);
            var root = Json.Parse(UsageSnapshot.Create(WidgetCards.Unavailable(), T, false, null, null, null, value));
            Assert(((object[])root["services"]).Select(s => Json.Str((Dictionary<string, object>)s, "name")).SequenceEqual(new[] { "Claude", "Codex", "Grok" }));
            var agy = Json.Obj(root, "antigravity");
            var windows = ((object[])agy["windows"]).Cast<Dictionary<string, object>>().ToArray();
            Assert(Json.Str(agy, "source") == "オンライン" && Json.Str(agy, "status") == "" && Json.Date(agy["recordedAt"]) == T && false.Equals(agy["needsLogin"]));
            Assert(windows.Select(w => Json.Str(w, "group") + " " + Json.Str(w, "shortLabel") + " " + Json.Str(w, "span") + " " + Json.Number(w["percent"])).SequenceEqual(new[] { "Gemini 5h 5h 75", "Gemini 週 week 39.52", "Claude・GPT 5h 5h 0", "Claude・GPT 週 week 0" }));
            Assert(Json.Date(windows[0]["resetsAt"]) == DateTimeOffset.Parse("2026-10-10T13:00:00Z") && windows[2]["resetsAt"] == null);
        });
        Check("Antigravity is left out of the shared data when there is none, and windows of other services have no group", () => {
            string json = UsageSnapshot.Create(WidgetCards.Sample(T), T, false, null, null, null, null);
            Assert(!json.Contains("antigravity") && !json.Contains("group"));
        });
    }
}
