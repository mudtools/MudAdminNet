using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Domain.System;

/// <summary>
/// AI 智能体自动运行记录（sys_ai_agent_run；docs/PRD/AI智能体自动任务运行时方案.md）：
/// 定时触发由执行器落一行 Pending，常驻运行时轮询领取并驱动会话，终态不可逆。
/// <para>
/// 口径：<see cref="RunKey"/> 唯一且由「任务 + 触发时刻」推导，重复投递只产生一行；
/// <see cref="OwnerUserId"/> 与 <see cref="ExecutedUserId"/> 分离——前者回答“谁配的”，后者回答“以谁的身份跑的”；
/// 任务策略不副本，运行时读 <c>sys_job.job_params</c>，本表只存本次运行的快照与预算消耗。
/// </para>
/// </summary>
public class SysAiAgentRun : AuditableEntity, IAggregateRoot
{
    /// <summary>状态：待运行（唯一可被领取的状态）</summary>
    public const string StatusPending = "Pending";

    /// <summary>状态：运行中（已领取并持有租约）</summary>
    public const string StatusRunning = "Running";

    /// <summary>状态：成功（会话自然结束且提案闭环）</summary>
    public const string StatusSucceeded = "Succeeded";

    /// <summary>状态：失败（不可重试错误或超尝试次数）</summary>
    public const string StatusFailed = "Failed";

    /// <summary>状态：需人工处理（超预算 / 模型请求人工输入 / 提案不可自动执行）</summary>
    public const string StatusNeedsAttention = "NeedsAttention";

    /// <summary>状态：已取消（用户主动取消）</summary>
    public const string StatusCancelled = "Cancelled";

    /// <summary>状态：已中断（实例掉线后由回收流程置入，仅内部过渡态，不对外展示）</summary>
    public const string StatusInterrupted = "Interrupted";

    /// <summary>运行身份模式：以任务创建者身份执行</summary>
    public const string IdentityCreator = "creator";

    /// <summary>运行身份模式：系统归因（无归属公共任务，强制只读）</summary>
    public const string IdentitySystem = "system";

    /// <summary>投递状态：待投递</summary>
    public const string DeliveryPending = "Pending";

    /// <summary>投递状态：已投递</summary>
    public const string DeliveryDelivered = "Delivered";

    /// <summary>投递状态：投递失败（不改运行终态）</summary>
    public const string DeliveryFailed = "Failed";

    /// <summary>投递状态：无需投递（未配置接收人时跳过）</summary>
    public const string DeliverySkipped = "Skipped";

    /// <summary>运行标识最大长度（同时用作会话标识长度上限）</summary>
    public const int RunKeyMaxLength = 64;

    /// <summary>状态列最大长度</summary>
    public const int StatusMaxLength = 20;

    /// <summary>错误码最大长度</summary>
    public const int ErrorCodeMaxLength = 64;

    /// <summary>错误信息最大长度（超出截断，避免单行膨胀）</summary>
    public const int ErrorMessageMaxLength = 500;

    /// <summary>结果摘要最大长度（超出截断后投递与展示）</summary>
    public const int ResultSummaryMaxLength = 2_000;

    /// <summary>租约超时回收转失败时的统一错误文案（存储层与运行时投递共用）</summary>
    public const string InterruptedMessage = "运行实例掉线，租约超时被回收";

    /// <summary>主键（应用侧雪花）</summary>
    public long Id { get; set; }

    /// <summary>幂等键：{jobId}:{fireTimeUtc:yyyyMMddHHmmss}（补跑冲突时追加 -m{n}），全局唯一</summary>
    public string RunKey { get; set; } = string.Empty;

    /// <summary>关联自定义任务（sys_job.job_id）</summary>
    public long JobId { get; set; }

    /// <summary>任务归属用户（sys_job.create_by）：审计“谁配的”</summary>
    public long OwnerUserId { get; set; }

    /// <summary>运行身份模式（creator / system）</summary>
    public string RunIdentity { get; set; } = IdentityCreator;

    /// <summary>实际执行身份用户（creator=创建者，system=0）</summary>
    public long ExecutedUserId { get; set; }

    /// <summary>本次运行会话标识（等于 RunKey，随会话表一并落库）</summary>
    public string SessionId { get; set; } = string.Empty;

    /// <summary>触发时锁定的智能体（运行期只读）</summary>
    public long? AgentId { get; set; }

    /// <summary>实际使用的智能体发布版本（运行期读最新发布快照后回填，便于按版本回溯）</summary>
    public long? AgentVersionId { get; set; }

    /// <summary>状态（见状态常量；终态不可逆）</summary>
    public string Status { get; set; } = StatusPending;

    /// <summary>已尝试次数（含当前）</summary>
    public int Attempts { get; set; }

    /// <summary>轮次预算（任务参数或默认值）</summary>
    public int MaxTurns { get; set; }

    /// <summary>已消耗轮次</summary>
    public int UsedTurns { get; set; }

    /// <summary>token 预算（0 表示不限）</summary>
    public int BudgetTokens { get; set; }

    /// <summary>已消耗 token</summary>
    public int UsedTokens { get; set; }

    /// <summary>运行租约到期时刻（UTC）；超时视为实例掉线，可被回收重领</summary>
    public DateTime? LeaseExpireAt { get; set; }

    /// <summary>开始时刻（UTC）</summary>
    public DateTime? StartedAt { get; set; }

    /// <summary>结束时刻（UTC）</summary>
    public DateTime? FinishedAt { get; set; }

    /// <summary>终态错误码</summary>
    public string? ErrorCode { get; set; }

    /// <summary>终态错误信息</summary>
    public string? ErrorMessage { get; set; }

    /// <summary>模型最终回答摘要（投递与列表展示用）</summary>
    public string? ResultSummary { get; set; }

    /// <summary>
    /// 工具调用轨迹 JSON（P3；仅自动运行写）：按调用顺序记录名称与结果摘要，
    /// 供详情页「轨迹」区回溯；交互对话恒为空。
    /// </summary>
    public string? ToolCallsJson { get; set; }

    /// <summary>结果投递状态（见投递常量）</summary>
    public string DeliveryStatus { get; set; } = DeliveryPending;

    /// <summary>终态集合：进入即不可再迁移（CAS 收敛与状态机门禁共用）</summary>
    public static IReadOnlySet<string> TerminalStatuses { get; } =
        new HashSet<string>(StringComparer.Ordinal)
        {
            StatusSucceeded, StatusFailed, StatusNeedsAttention, StatusCancelled
        };

    /// <summary>状态迁移是否合法：只有 Pending/Running/Interrupted 可迁移，且不得迁入自身以外的终态再迁出</summary>
    public static bool IsValidTransition(string from, string to)
    {
        if (string.Equals(from, to, StringComparison.Ordinal))
        {
            return true;
        }

        // 终态不可逆
        if (TerminalStatuses.Contains(from))
        {
            return false;
        }

        return from switch
        {
            StatusPending => to is StatusRunning or StatusCancelled,
            StatusRunning => to is StatusSucceeded or StatusFailed or StatusNeedsAttention
                or StatusCancelled or StatusInterrupted,
            StatusInterrupted => to is StatusPending or StatusFailed,
            _ => false
        };
    }

    /// <summary>生成幂等键：同一任务同一触发秒只允许一行；手动补跑由调用方追加后缀保证多次可区分</summary>
    public static string BuildRunKey(long jobId, DateTimeOffset fireTimeUtc)
        => $"{jobId}:{fireTimeUtc.ToUniversalTime():yyyyMMddHHmmss}";

    /// <summary>按追加序号生成补跑标识：{基础键}-m{n}</summary>
    public static string BuildManualRunKey(string baseRunKey, int sequence)
        => $"{baseRunKey}-m{Math.Max(1, sequence)}";

    /// <summary>人工重跑标识：{基础键}-manual-{n}；与计划触发键区分，保证多次重跑互不覆盖</summary>
    public static string BuildManualRetryRunKey(string baseRunKey, int sequence)
        => $"{baseRunKey}-manual-{Math.Max(1, sequence)}";
}
