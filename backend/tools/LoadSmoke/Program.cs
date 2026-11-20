using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;

// 轻量负载基线工具（docs §9 M2 WP2.9 的零依赖执行器）：
// 登录一次 → N 并发持续压测一个读端点 → 输出 RPS 与 P50/P95/P99，便于对 Java 源端与 .NET 端跑同一组参数。
// 用法（不在 slnx，属手工工具；禁止在 CI 中自动运行）：
//   dotnet run --project tools/LoadSmoke -- --base http://127.0.0.1:5082 --path "/system/user/list?pageNum=1&pageSize=10" \
//       --concurrency 16 --seconds 15 --user admin --password admin123
var argsMap = ParseArgs(args);
string Get(string key, string fallback) => argsMap.TryGetValue(key, out var value) ? value : fallback;

var baseUrl = Get("base", "http://127.0.0.1:5082").TrimEnd('/');
var path = Get("path", "/system/user/list?pageNum=1&pageSize=10");
var concurrency = int.Parse(Get("concurrency", "16"), CultureInfo.InvariantCulture);
var seconds = int.Parse(Get("seconds", "15"), CultureInfo.InvariantCulture);
var warmupSeconds = int.Parse(Get("warmup", "2"), CultureInfo.InvariantCulture);
var userName = Get("user", "admin");
var password = Get("password", "admin123");
var clientId = Get("clientid", "e5cd7e4891bf95d1d19206ce24a7b32e");

using var handler = new SocketsHttpHandler
{
    MaxConnectionsPerServer = concurrency,
    PooledConnectionLifetime = TimeSpan.FromMinutes(5)
};
using var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(30) };

// —— 登录（契约同 plus-ui：snake_case 的 access_token）——
using var loginResponse = await http.PostAsJsonAsync($"{baseUrl}/auth/login", new
{
    clientId,
    grantType = "password",
    username = userName,
    password
});
var loginBody = await loginResponse.Content.ReadAsStringAsync();
var loginJson = JsonNode.Parse(loginBody);
var token = loginJson?["data"]?["access_token"]?.GetValue<string>();
if (loginResponse.StatusCode != HttpStatusCode.OK || string.IsNullOrEmpty(token))
{
    Console.Error.WriteLine($"登录失败：HTTP {(int)loginResponse.StatusCode} {loginBody}");
    return 2;
}

Console.WriteLine($"目标 {baseUrl}{path}｜并发 {concurrency}｜时长 {seconds}s｜用户 {userName}");

var latencies = new ConcurrentBag<double>();
var statusCounts = new ConcurrentDictionary<int, int>();
var failures = new ConcurrentQueue<string>();

async Task WorkerAsync(CancellationToken ct)
{
    while (!ct.IsCancellationRequested)
    {
        // HttpRequestMessage 不可复用（只能发送一次），每轮新建
        using var request = new HttpRequestMessage(HttpMethod.Get, baseUrl + path);
        request.Headers.Add("Authorization", "Bearer " + token);
        request.Headers.Add("clientid", clientId);
        var watch = Stopwatch.StartNew();
        try
        {
            using var response = await http.SendAsync(request, ct);
            var body = await response.Content.ReadAsStringAsync(ct);
            watch.Stop();
            var status = (int)response.StatusCode;
            statusCounts.AddOrUpdate(status, 1, (_, current) => current + 1);
            if (status != 200)
            {
                if (failures.Count < 5)
                {
                    failures.Enqueue($"HTTP {status}: {body[..Math.Min(body.Length, 200)]}");
                }
                continue;
            }

            latencies.Add(watch.Elapsed.TotalMilliseconds);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            break;
        }
        catch (Exception ex)
        {
            watch.Stop();
            statusCounts.AddOrUpdate(-1, 1, (_, current) => current + 1);
            if (failures.Count < 5)
            {
                failures.Enqueue(ex.Message);
            }

            // 避免异常路径空转打满 CPU
            await Task.Delay(50, CancellationToken.None);
        }
    }
}

// —— 预热（不计入统计）——
using (var warmupCts = new CancellationTokenSource(TimeSpan.FromSeconds(warmupSeconds)))
{
    await Task.WhenAll(Enumerable.Range(0, Math.Max(1, concurrency / 2)).Select(_ => WorkerAsync(warmupCts.Token)));
}
latencies.Clear();
statusCounts.Clear();

using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(seconds));
await Task.WhenAll(Enumerable.Range(0, concurrency).Select(_ => WorkerAsync(cts.Token)));

var samples = latencies.ToArray();
if (samples.Length == 0)
{
    Console.Error.WriteLine("没有成功样本，请检查路径/权限。失败样例：\n  " + string.Join("\n  ", failures));
    return 3;
}

Array.Sort(samples);
static double Percentile(double[] sorted, double p)
    => sorted[Math.Clamp((int)Math.Ceiling(p / 100d * sorted.Length) - 1, 0, sorted.Length - 1)];

var total = samples.Length;
var summary = new
{
    target = baseUrl + path,
    concurrency,
    seconds,
    success = total,
    failed = statusCounts.Where(pair => pair.Key != 200).Sum(pair => pair.Value),
    rps = Math.Round(total / (double)seconds, 1),
    latencyMs = new
    {
        mean = Math.Round(samples.Average(), 1),
        p50 = Math.Round(Percentile(samples, 50), 1),
        p95 = Math.Round(Percentile(samples, 95), 1),
        p99 = Math.Round(Percentile(samples, 99), 1),
        max = Math.Round(samples[^1], 1)
    },
    statusCounts
};

Console.WriteLine(JsonSerializer.Serialize(summary, new JsonSerializerOptions
{
    WriteIndented = true,
    Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
}));

if (!failures.IsEmpty)
{
    Console.WriteLine("失败样例：\n  " + string.Join("\n  ", failures));
}

return summary.failed == 0 ? 0 : 4;

static Dictionary<string, string> ParseArgs(string[] raw)
{
    var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    for (var i = 0; i < raw.Length; i++)
    {
        if (!raw[i].StartsWith("--", StringComparison.Ordinal))
        {
            continue;
        }

        var key = raw[i][2..];
        if (i + 1 < raw.Length && !raw[i + 1].StartsWith("--", StringComparison.Ordinal))
        {
            map[key] = raw[++i];
        }
        else
        {
            map[key] = "true";
        }
    }

    return map;
}
