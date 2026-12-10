using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace AIUsageManager
{
    public sealed class AntigravityUsage
    {
        internal static readonly string[] Arguments = new string[0];
        public AntigravityUsage() { }
        internal AntigravityUsage(Func<string> find, Func<string, CancellationToken, Task<NowDoingScriptResult>> run, Func<DateTimeOffset> clock) { }
        public Task<ServiceUsage> FetchAsync(CancellationToken cancellation, bool manual) { return Task.FromResult(ServiceUsage.Empty("", "")); }
        internal static string Find(string localAppData, string searchPath) { return ""; }
        internal static ServiceUsage Parse(string json, DateTimeOffset at) { return new ServiceUsage { Name = "" }; }
    }
}
