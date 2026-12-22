using System.Net.Sockets;

using Npgsql;

using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.AiKnowledge.Application.VectorSync;

/// <summary>
/// 向量写入重试退避：<b>只对瞬时错误重试</b>，配置 / 契约类错误立即失败（不消耗重试次数）。
/// <para>
/// 不引入 Polly——判定与退避都收敛在本文件，模块保持零新增依赖。幂等性由存储实现保证
/// （PgVector 用 <c>ON CONFLICT DO UPDATE</c>、Qdrant 用稳定 UUID upsert），因此重放安全。
/// </para>
/// <para>
/// <b>为什么沿异常链往下找</b>：<c>PgVectorVectorStore.ExecuteAsync</c> 会把底层异常替换成中文业务异常
/// （避免把主机/凭据泄漏到上层），瞬时信息只留在 <see cref="Exception.InnerException"/> 里。
/// </para>
/// <para>
/// 次数与退避基数来自 <see cref="AiRagOptions"/>（启动期已校验取值域），本文件只做换算与抖动。
/// </para>
/// </summary>
internal static class VectorSyncRetryPolicy
{
    /// <summary>单次同步允许的最大退避（毫秒）：避免超大基数把批次长时间卡死。</summary>
    private const int MaxDelayMs = 120_000;

    /// <summary>退避倍率：第 n 次失败后等待基数 × 4^(n−1)，与既有退避形状一致。</summary>
    private const double DelayFactor = 4d;

    /// <summary>是否属于可重试的瞬时错误；维度不符、集合名非法、连接串缺失等一律返回 false。</summary>
    public static bool IsTransient(Exception? exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            switch (current)
            {
                case HttpRequestException:
                case TimeoutException:
                case SocketException:
                    return true;
                case NpgsqlException npgsql when npgsql.IsTransient:
                    return true;
                case TaskCanceledException canceled when canceled.InnerException is TimeoutException:
                    return true;
            }
        }

        return false;
    }

    /// <summary>总尝试次数 = 首次 + 配置的重试次数；<c>VectorSyncMaxRetries=0</c> 表示只尝试一次。</summary>
    public static int ResolveMaxAttempts(AiRagOptions rag)
        => Math.Clamp(rag.VectorSyncMaxRetries, 0, 5) + 1;

    /// <summary>第 <paramref name="attempt"/> 次失败后的等待时长（指数退避，±20% 抖动，避免多实例同时重试）。</summary>
    public static TimeSpan GetDelay(int attempt, int baseMs)
    {
        var exponent = Math.Clamp(attempt - 1, 0, 30);
        var basis = Math.Clamp(baseMs, 1, 60_000);
        var delay = basis * Math.Pow(DelayFactor, exponent);
        var jitter = 0.8d + (Random.Shared.NextDouble() * 0.4d);
        return TimeSpan.FromMilliseconds(Math.Min(delay * jitter, MaxDelayMs));
    }
}
