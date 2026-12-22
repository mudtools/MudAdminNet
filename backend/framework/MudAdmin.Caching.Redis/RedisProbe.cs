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

    /// <summary>
    /// 把连接异常归类为安装向导可展示的 category/message/advice（文案与历史实现一致）。
    /// 优先按 StackExchange.Redis 异常类型分流（文案随版本变化，类型稳定），文本关键词只作兜底。
    /// </summary>
    public static RedisProbeResult Classify(Exception exception)
    {
        if (exception is RedisServerException || exception.InnerException is RedisServerException)
        {
            // 服务端明确应答（NOAUTH / WRONGPASS）：文案异常时也不误判为网络问题
            return AuthFailure;
        }

        if (exception is RedisConnectionException or RedisTimeoutException
            || exception.InnerException is RedisConnectionException or RedisTimeoutException)
        {
            return NetworkFailure;
        }

        return ClassifyByText(exception);
    }

    private static RedisProbeResult ClassifyByText(Exception exception)
    {
        var text = (exception.Message + " " + exception.InnerException?.Message).ToLowerInvariant();

        if (AuthKeywords.Any(keyword => text.Contains(keyword, StringComparison.Ordinal)))
        {
            return AuthFailure;
        }
        if (NetworkKeywords.Any(keyword => text.Contains(keyword, StringComparison.Ordinal)))
        {
            return NetworkFailure;
        }
        return InternalFailure;
    }

    private static readonly string[] AuthKeywords =
        ["password", "authentication", "wrongpass", "noauth", "sent auth", "invalid username"];

    private static readonly string[] NetworkKeywords =
        ["timeout", "timed out", "unable to connect", "connection refused", "no such host", "socket"];

    private static RedisProbeResult AuthFailure =>
        new(false, "缓存密码不正确", null, "请核对缓存密码；没有密码时请留空。", "auth");

    private static RedisProbeResult NetworkFailure =>
        new(false, "无法连接缓存服务", null, "请检查主机、端口、防火墙，并确认缓存服务已启动。", "network");

    private static RedisProbeResult InternalFailure =>
        new(false, "缓存连接失败", null, "请检查连接信息后重试；缓存不可用时系统无法登录。", "internal");
}
