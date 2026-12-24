using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Domain.AI;

/// <summary>
/// Push 运行态（sys_ai_push_turn）：长任务 / 自动运行一轮对话的生命周期与信号载体。
/// <para>
/// 状态权威在本行：单飞靠 run_id 唯一索引 + 条件更新（CAS），重启归位靠租约过期回收；
/// 内存信号只做低延迟传递，进程崩溃后由 <see cref="LeaseExpireAt"/> 收敛回 idle。
/// </para>
/// </summary>
public class SysAiPushTurn : AuditableEntity, IAggregateRoot
{
    /// <summary>状态：空闲（无运行或本轮已结束）</summary>
    public const string StatusIdle = "idle";

    /// <summary>状态：规划中（已登记，未进入执行边界）</summary>
    public const string StatusPlanning = "planning";

    /// <summary>状态：执行中</summary>
    public const string StatusActive = "active";

    /// <summary>状态：停止中（等待安全边界收口）</summary>
    public const string StatusStopping = "stopping";

    /// <summary>纠偏载荷 JSON 最大长度（超出截断，防止单行膨胀）</summary>
    public const int PreemptPayloadMaxLength = 4_000;

    /// <summary>状态列最大长度</summary>
    public const int StatusMaxLength = 20;

    /// <summary>停止模式列最大长度</summary>
    public const int StopModeMaxLength = 16;

    /// <summary>会话标识列最大长度（与会话表标识口径一致）</summary>
    public const int SessionIdMaxLength = 64;

    /// <summary>主键（应用侧雪花）</summary>
    public long Id { get; set; }

    /// <summary>本次运行标识（幂等键，全局唯一）</summary>
    public long RunId { get; set; }

    /// <summary>所属会话标识（对话会话标识，供归属校验与列表查询）</summary>
    public string SessionId { get; set; } = string.Empty;

    /// <summary>会话内轮次序号（从 1 开始）</summary>
    public int TurnNo { get; set; }

    /// <summary>状态（见状态常量）</summary>
    public string Status { get; set; } = StatusIdle;

    /// <summary>待消费的纠偏载荷 JSON（写入后等待安全边界注入，消费后由运行时清空）</summary>
    public string? PreemptPayloadJson { get; set; }

    /// <summary>停止模式（graceful / immediate；见 <c>AiPushStopModes</c>）</summary>
    public string? StopMode { get; set; }

    /// <summary>运行租约到期时刻（UTC）；超时视为实例掉线，可被回收归位 idle</summary>
    public DateTime? LeaseExpireAt { get; set; }

    /// <summary>状态迁移是否合法：终态只有 idle，进入即收敛；停止中只允许归 idle 或恢复 active。</summary>
    public static bool IsValidTransition(string from, string to)
    {
        if (string.Equals(from, to, StringComparison.Ordinal))
        {
            return true;
        }

        return from switch
        {
            StatusIdle => to is StatusPlanning,
            StatusPlanning => to is StatusActive or StatusStopping or StatusIdle,
            StatusActive => to is StatusStopping or StatusIdle,
            StatusStopping => to is StatusIdle or StatusActive,
            _ => false
        };
    }
}
