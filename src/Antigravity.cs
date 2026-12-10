using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace AIUsageManager
{
    // Antigravity's usage, read by running its official CLI (agy usage). Google's terms forbid other software to use the
    // Antigravity login itself, so this app never reads it; running the CLI without a window is allowed.
    public sealed class AntigravityUsage
    {
        const string ServiceName = "Antigravity";
        const int MaxGroups = 4;
        // agy keeps only about its 20 newest log files. Without NUL these runs would push out the logs of the user's own.
        internal static readonly string[] Arguments = { "--log-file", "NUL", "usage", "--json" };
        static readonly NowDoingScriptLimits Limits = new NowDoingScriptLimits { TimeoutMs = 30000, MaxBytes = 65536, MaxLines = int.MaxValue };
        // A little under two 5-minute refreshes, so every second one runs the CLI. Every third would leave values that
        // are 15 minutes old, which count as saved values and give no warnings.
        static readonly TimeSpan Timed = TimeSpan.FromMinutes(9), ByHand = TimeSpan.FromMinutes(3);
        readonly Func<string> find;
        readonly Func<string, CancellationToken, Task<NowDoingScriptResult>> run;
        readonly Func<DateTimeOffset> clock;
        ServiceUsage last;
        DateTimeOffset? tried;
        bool failed;

        public AntigravityUsage() : this(
            () => Find(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Environment.GetEnvironmentVariable("PATH")),
            (path, cancellation) => NowDoingScript.RunAsync("\"" + path + "\"", Arguments, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), Limits, cancellation),
            () => DateTimeOffset.UtcNow) { }
        internal AntigravityUsage(Func<string> find, Func<string, CancellationToken, Task<NowDoingScriptResult>> run, Func<DateTimeOffset> clock)
        { this.find = find; this.run = run; this.clock = clock; }

        // Null when the CLI is not installed; a failure is a result with a Status. One call at a time.
        public Task<ServiceUsage> FetchAsync(CancellationToken cancellation, bool manual)
        {
            // Looking through PATH and starting a large program can take a while: never on the UI thread.
            return Task.Run(() => Fetch(cancellation, manual));
        }
        async Task<ServiceUsage> Fetch(CancellationToken cancellation, bool manual)
        {
            string path = find();
            if (path == null) { last = null; tried = null; failed = false; return null; }
            var now = clock();
            var wait = !manual ? Timed : failed ? TimeSpan.Zero : ByHand;
            // A last run that lies in the future (the clock was set back) does not count.
            if (tried.HasValue && tried.Value <= now && now - tried.Value < wait) return Shown();
            tried = now;
            ServiceUsage value = null;
            try
            {
                var result = await run(path, cancellation).ConfigureAwait(false);
                if (result.Ok) value = Parse(result.Output, clock());
            }
            // The reason is not shown: the CLI's own text may contain the account or folder names.
            catch (Exception) { }
            failed = value == null;
            if (!failed) last = value;
            return Shown();
        }
        ServiceUsage Shown()
        {
            if (last == null)
            {
                var missing = ServiceUsage.Empty(ServiceName, "取得できません・ターミナルで agy usage を確認");
                missing.Plan = "";
                return missing;
            }
            if (failed) last.Status = "取得できません・前回の値を表示";
            return last;
        }

        // The official installer's folder first, then absolute PATH entries.
        internal static string Find(string localAppData, string searchPath)
        {
            var folders = new[] { Path.Combine(localAppData, "agy", "bin") }.Concat(LoginLauncher.SearchFolders(searchPath));
            foreach (string folder in folders)
            {
                try { string path = Path.Combine(folder, "agy.exe"); if (File.Exists(path)) return path; }
                catch (ArgumentException) { }
            }
            return null;
        }

        // The answer of `agy usage --json`; its form is not documented. Null when it has no percentage.
        internal static ServiceUsage Parse(string json, DateTimeOffset at)
        {
            var root = json == null ? null : Json.Parse(json);
            if (Json.Str(root, "status") != "SUCCESS") return null;
            var groups = Json.Get(Json.Obj(Json.Obj(root, "command"), "data"), "groups") as object[];
            if (groups == null) return null;
            var result = new ServiceUsage { Name = ServiceName, Plan = "", Source = "オンライン", RecordedAt = at };
            var names = new List<string>();
            foreach (var item in groups)
            {
                var group = item as Dictionary<string, object>;
                string name = GroupName(Json.Str(group, "name"));
                var buckets = Json.Get(group, "buckets") as object[];
                if (name == null || buckets == null || names.Contains(name) || names.Count >= MaxGroups) continue;
                names.Add(name);
                UsageWindow session = null, weekly = null;
                foreach (var entry in buckets)
                {
                    var bucket = entry as Dictionary<string, object>;
                    var percent = Used(Json.Get(bucket, "remaining_fraction"));
                    var reset = Json.Date(Json.Get(bucket, "reset_time"));
                    switch (Json.Str(bucket, "window"))
                    {
                        case "5h": if (session == null) session = UsageWindow.Grouped(UsageSpan.FiveHour, name, percent, reset); break;
                        case "weekly": if (weekly == null) weekly = UsageWindow.Grouped(UsageSpan.Week, name, percent, reset); break;
                    }
                }
                if (session != null) result.Windows.Add(session);
                if (weekly != null) result.Windows.Add(weekly);
            }
            return result.HasData ? result : null;
        }
        // The CLI gives what is left (0 to 1); this app shows what is used. Anything else is unknown.
        static double? Used(object remaining)
        {
            var left = Json.Number(remaining);
            return left >= 0 && left <= 1 ? Math.Round((1 - left.Value) * 100, 2) : (double?)null;
        }
        static string GroupName(string raw)
        {
            string name = (raw ?? "").Trim();
            if (name.EndsWith(" models", StringComparison.OrdinalIgnoreCase)) name = name.Substring(0, name.Length - 7);
            switch (name.ToLowerInvariant())
            {
                case "gemini": return "Gemini";
                case "claude and gpt": return "Claude・GPT";
                default: return UsageWindow.CleanModelName(name);
            }
        }
    }
}
