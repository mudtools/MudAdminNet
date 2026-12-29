using MudAdmin.Api.Contracts.AI;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Modules.AiOrchestration.Domain;

/// <summary>
/// 编排运行态（sys_ai_workflow_run）：交互对话与自动运行共用的图运行记录。
/// <para>
/// 与 <c>sys_ai_agent_run</c> 的边界：后者是定时任务专用（JobId 非空、SessionId=RunKey、无图语义），
/// 本表承载 config/graph 分流后的 graph 运行（含人工挂起），两者不互相复用。
/// </para>
/// <para>
/// 幂等键 <see cref="RunKey"/> 全局唯一；状态迁移一律条件更新（CAS），终态不可逆。
/// </para>
/// </summary>
public class SysAiWorkflowRun : AuditableEntity, IAggregateRoot
{
    /// <summary>来源：交互对话</summary>
    public const string SourceChat = "chat";

    /// <summary>来源：自动运行</summary>
    public const string SourceAutomation = "automation";

    /// <summary>运行标识最大长度</summary>
    public const int RunKeyMaxLength = 64;

    /// <summary>状态列最大长度</summary>
    public const int StatusMaxLength = 20;

    /// <summary>编排模式列最大长度（config/graph）</summary>
    public const int OrchestrationModeMaxLength = 16;

    /// <summary>节点 id 列最大长度</summary>
    public const int NodeIdMaxLength = 128;

    /// <summary>DSL 语义哈希 / 编译器版本列最大长度</summary>
    public const int HashMaxLength = 64;

    /// <summary>错误码列最大长度</summary>
    public const int ErrorCodeMaxLength = 64;

    /// <summary>错误信息最大长度（超出截断）</summary>
    public const int ErrorMessageMaxLength = 500;

    /// <summary>失败节点明细 JSON 长度上限（仅展示用，超出截断）</summary>
    public const int FailedNodesMaxLength = 4_000;

    /// <summary>主键（应用侧雪花）</summary>
    public long Id { get; set; }

    /// <summary>幂等键：交互为会话内轮次键，自动运行为任务触发键；全局唯一</summary>
    public string RunKey { get; set; } = string.Empty;

    /// <summary>来源：chat / automation（见 Source* 常量）</summary>
    public string Source { get; set; } = SourceChat;

    /// <summary>自动运行时关联自定义任务（sys_job.job_id）；交互为空</summary>
    public long? JobId { get; set; }

    /// <summary>交互对话会话标识（sys_ai_chat_session.session_id）；自动运行为空</summary>
    public string? SessionId { get; set; }

    /// <summary>触发时锁定的智能体（运行期只读）</summary>
    public long AgentId { get; set; }

    /// <summary>实际使用的智能体发布版本（发布快照冻结 DSL）</summary>
    public long AgentVersionId { get; set; }

    /// <summary>编排模式（config/graph；取自发布快照）</summary>
    public string OrchestrationMode { get; set; } = AiOrchestrationModes.Config;

    /// <summary>运行绑定快照的 DSL 语义哈希（排除布局）</summary>
    public string WorkflowDslHash { get; set; } = string.Empty;

    /// <summary>运行绑定快照的 DSL schema 版本</summary>
    public int WorkflowSchemaVersion { get; set; }

    /// <summary>运行绑定快照的编译器版本（恢复校验三元组之一）</summary>
    public string CompilerVersion { get; set; } = string.Empty;

    /// <summary>状态（见 AiWorkflowRunStatuses；终态不可逆）</summary>
    public string Status { get; set; } = AiWorkflowRunStatuses.Pending;

    /// <summary>最近完成的节点 id（时间线与断线重连定位用）</summary>
    public string? CurrentNodeId { get; set; }

    /// <summary>最近一次检查点行 ID</summary>
    public long? CheckpointId { get; set; }

    /// <summary>由哪次运行恢复而来（人工续跑链路追溯）</summary>
    public long? ResumeFromRunId { get; set; }

    /// <summary>分叉来源检查点主键；非分叉运行为空</summary>
    public long? ForkedFromCheckpointId { get; set; }

    /// <summary>失败节点明细 JSON（failFast 终止或跳过策略下保留）</summary>
    public string? FailedNodesJson { get; set; }

    /// <summary>已执行节点数（不含跳过）</summary>
    public int UsedNodes { get; set; }

    /// <summary>单次运行节点数预算</summary>
    public int BudgetNodes { get; set; }

    /// <summary>token 预算（0 表示不限）</summary>
    public int BudgetTokens { get; set; }

    /// <summary>已消耗 token</summary>
    public int UsedTokens { get; set; }

    /// <summary>开始时刻（UTC）</summary>
    public DateTime? StartedAt { get; set; }

    /// <summary>结束时刻（UTC）</summary>
    public DateTime? FinishedAt { get; set; }

    /// <summary>执行租约到期时刻（UTC）；挂起与终态时为空</summary>
    public DateTime? LeaseExpireAt { get; set; }

    /// <summary>终态错误码</summary>
    public string? ErrorCode { get; set; }

    /// <summary>终态错误信息</summary>
    public string? ErrorMessage { get; set; }

    /// <summary>终态集合：进入即不可再迁移（CAS 收敛与状态机门禁共用）</summary>
    public static IReadOnlySet<string> TerminalStatuses { get; } =
        new HashSet<string>(StringComparer.Ordinal)
        {
            AiWorkflowRunStatuses.Succeeded,
            AiWorkflowRunStatuses.Failed,
            AiWorkflowRunStatuses.NeedsAttention,
            AiWorkflowRunStatuses.Cancelled
        };

    /// <summary>
    /// 状态迁移是否合法：Pending/Running/WaitingForUser 可迁移，终态不可逆；
    /// WaitingForUser 只能被显式恢复（→Running）或取消/失败收敛，禁止超时自动继续。
    /// </summary>
    public static bool IsValidTransition(string from, string to)
    {
        if (string.Equals(from, to, StringComparison.Ordinal))
        {
            return true;
        }

        if (TerminalStatuses.Contains(from))
        {
            return false;
        }

        return from switch
        {
            AiWorkflowRunStatuses.Pending => to is AiWorkflowRunStatuses.Running
                or AiWorkflowRunStatuses.WaitingForUser
                or AiWorkflowRunStatuses.Cancelled,
            AiWorkflowRunStatuses.Running => to is AiWorkflowRunStatuses.WaitingForUser
                or AiWorkflowRunStatuses.Succeeded or AiWorkflowRunStatuses.Failed
                or AiWorkflowRunStatuses.NeedsAttention or AiWorkflowRunStatuses.Cancelled,
            AiWorkflowRunStatuses.WaitingForUser => to is AiWorkflowRunStatuses.Running
                or AiWorkflowRunStatuses.Cancelled or AiWorkflowRunStatuses.Failed,
            _ => false
        };
    }
}
