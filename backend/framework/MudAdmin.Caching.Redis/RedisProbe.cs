using System.Diagnostics;

using StackExchange.Redis;

namespace MudAdmin.Caching.Redis;

/// <summary>安装向导缓存探测结果（与数据库探测同构：成功详情 / 失败原因与建议）。</summary>
public sealed record RedisProbeResult(bool Success, string Message, string? Detail, string? Advice,
    string? Category = null);

/// <summary>
/// 安装期 Redis 连接探测：连接串由安装向导拼装，探测实现留在缓存适配器内，
/// 组合根不再直接持有 StackExchange.Redis。
/// </summary>
public static class RedisProbe
{
    /// <summary>按连接串连接并执行 PING；异常由调用方记录并调用 <see cref="Classify"/> 归类。</summary>
    public static async Task<RedisProbeResult> ProbeAsync(string connectionString, TimeSpan timeout,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        var options = ConfigurationOptions.Parse(connectionString);
        options.AbortOnConnectFail = false;
        options.ConnectTimeout = (int)timeout.TotalMilliseconds;
        options.SyncTimeout = (int)timeout.TotalMilliseconds;
        options.ConnectRetry = 1;

        await using var multiplexer = await ConnectionMultiplexer.ConnectAsync(options);
        var stopwatch = Stopwatch.StartNew();
        await multiplexer.GetDatabase().PingAsync();
        stopwatch.Stop();

        return new RedisProbeResult(true, "连接成功", $"响应耗时 {stopwatch.ElapsedMilliseconds} ms", null, "ok");
    }

    /// <summary>把连接异常归类为安装向导可展示的 category/message/advice（文案与历史实现一致）。</summary>
    public static RedisProbeResult Classify(Exception exception)
    {
        var text = (exception.Message + " " + exception.InnerException?.Message).ToLowerInvariant();

        if (text.Contains("password") || text.Contains("authentication") || text.Contains("wrongpass") || text.Contains("auth"))
        {
            return new RedisProbeResult(false, "缓存密码不正确", null, "请核对缓存密码；没有密码时请留空。", "auth");
        }
        if (text.Contains("timeout") || text.Contains("timed out") || text.Contains("unable to connect")
            || text.Contains("connection refused") || text.Contains("no such host") || text.Contains("socket"))
        {
            return new RedisProbeResult(false, "无法连接缓存服务", null,
                "请检查主机、端口、防火墙，并确认缓存服务已启动。", "network");
        }
        return new RedisProbeResult(false, "缓存连接失败", null,
            "请检查连接信息后重试；缓存不可用时系统无法登录。", "internal");
    }
}