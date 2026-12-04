using System.Net.Sockets;

using Npgsql;

namespace MudAdmin.Modules.AiKnowledge.Application.VectorSync;

/// <summary>
/// F-27 向量写入重试退避：<b>只对瞬时错误重试</b>，配置 / 契约类错误立即失败（不消耗重试次数）。
/// <para>
/// 不引入 Polly——判定与退避都收敛在本文件，模块保持零新增依赖。幂等性由存储实现保证
/// （PgVector 用 <c>ON CONFLICT DO UPDATE</c>、Qdrant 用稳定 UUID upsert），因此重放安全。
/// </para>
/// <para>
/// <b>为什么沿异常链往下找</b>：<c>PgVectorVectorStore.ExecuteAsync</c> 会把底层异常替换成中文业务异常
/// （避免把主机/凭据泄漏到上层），瞬时信息只留在 <see cref="Exception.InnerException"/> 里。
/// </para>
/// </summary>
internal static class VectorSyncRetryPolicy
{
    /// <summary>最多尝试次数（含首次）</summary>
    public const int MaxAttempts = 3;

    /// <summary>第 1 / 2 次失败后的退避基数（毫秒）；第 3 次失败不再等待</summary>
    private static readonly int[] BaseDelaysMs = [200, 800, 3200];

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

    /// <summary>第 <paramref name="attempt"/> 次失败后的等待时长（±20% 抖动，避免多实例同时重试）。</summary>
    public static TimeSpan GetDelay(int attempt)
    {
        var index = Math.Clamp(attempt - 1, 0, BaseDelaysMs.Length - 1);
        var jitter = 0.8d + (Random.Shared.NextDouble() * 0.4d);
        return TimeSpan.FromMilliseconds(BaseDelaysMs[index] * jitter);
    }
}
