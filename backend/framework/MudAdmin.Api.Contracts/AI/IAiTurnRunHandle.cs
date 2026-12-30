namespace MudAdmin.Api.Contracts.AI;

/// <summary>
/// 交互对话运行句柄：进程内注册表的低延迟信号载体（权威即内存，进程重启后交互短流自然失效）。
/// <para>
/// 只暴露护栏与协调器需要的状态/信号；追加队列的入队/出队由注册表与护栏在安全边界消费，
/// 不与长任务 Push 句柄（<c>AiPushTurnHandle</c>）互转，两套真相源不混合。
/// </para>
/// </summary>
public interface IAiTurnRunHandle
{
    /// <summary>运行标识（SSE run 帧与回复 pushRunId 复用）。</summary>
    long RunId { get; }

    /// <summary>内存镜像状态（running / stopping / stopped / completed / failed）。</summary>
    string Status { get; }

    /// <summary>停止模式（graceful / immediate）；未请求为 null。</summary>
    string? StopMode { get; }

    /// <summary>停止信号是否已生效。</summary>
    bool IsStopRequested { get; }

    /// <summary>立即停止是否已触发取消源。</summary>
    bool IsImmediateStop { get; }

    /// <summary>
    /// 立即停止取消令牌：句柄生命周期内恒定，首次访问即创建。
    /// 引擎把它链接进每次模型步令牌，使 immediate 信号能即时中断在途调用。
    /// </summary>
    CancellationToken ImmediateStopToken { get; }

    /// <summary>更新内存镜像状态（终态/停止收口由引擎与控制器写入）。</summary>
    void SetStatus(string status);

    /// <summary>进入执行边界：刷新活跃时刻（进程内句柄无租约/落库副作用）。</summary>
    Task MarkActiveAsync(CancellationToken ct);

    /// <summary>消费一次 graceful 停止信号：仅在「已请求、非 immediate、未消费」时返回 true。</summary>
    bool TryConsumeGracefulStop();

    /// <summary>已接收追加条数（查询快照与 SSE 回执对账用；时间戳/正文不入句柄）。</summary>
    int AppendedCount { get; }

    /// <summary>
    /// 步前取出最早一条待追加输入：护栏在下一次模型步把它合并进消息副本（每条独立 user 消息），
    /// 已消费不会重复出现；空队列返回 false。
    /// </summary>
    bool TryDequeuePendingInput(out string content);
}
