namespace MudAdmin.SharedKernel.Options;

/// <summary>
/// 数据保留期（配置节 <c>Retention</c>）：所有"过期数据自动清理"的天数唯一入口。
/// <para>
/// 统一语义：<c>&lt;= 0</c> 表示不自动清理（保留数据，由运维手工处置）；
/// 取值范围由 <c>RetentionOptionsValidator</c> 在启动期校验（上限 <see cref="MaxDays"/>）。
/// </para>
/// <para>
/// 各清理任务、回收站、访问日志与技能字节回收共用本类，禁止再在
/// <c>Scheduling</c> / <c>DocumentLibrary</c> / <c>Workflow:Integration</c> / <c>Ai:Skill</c> 各留一份。
/// </para>
/// </summary>
public sealed class RetentionOptions
{
    /// <summary>配置节名</summary>
    public const string SectionName = "Retention";

    /// <summary>保留天数上限（约 10 年）：超过即视为配置错误</summary>
    public const int MaxDays = 3650;

    /// <summary>操作日志（sys_oper_log）保留天数；job 侧 operLogClean 分批清理</summary>
    public int OperLogDays { get; set; } = 180;

    /// <summary>登录日志（sys_login_info）保留天数；loginInfoClean 分批清理</summary>
    public int LoginLogDays { get; set; } = 90;

    /// <summary>调度日志（sys_job_log）保留天数；jobLogClean 每日清理</summary>
    public int JobLogDays { get; set; } = 30;

    /// <summary>AI 会话与轮次（sys_ai_chat_session / sys_ai_chat_turn）保留天数；aiChatSessionClean 分批清理</summary>
    public int AiChatSessionDays { get; set; } = 90;

    /// <summary>
    /// AI 自动运行记录（sys_ai_agent_run）保留天数；aiAgentRunClean 分批清理。
    /// 仅删已终态且超过保留期的运行行，会话轮次与操作日志不受影响。
    /// </summary>
    public int AiAgentRunDays { get; set; } = 90;

    /// <summary>文档回收站保留天数；documentRecycleCleanup 清理</summary>
    public int DocumentRecycleDays { get; set; } = 30;

    /// <summary>文档访问日志保留天数；documentAccessLogCleanup 清理</summary>
    public int DocumentAccessLogDays { get; set; } = 90;

    /// <summary>工作流触发器执行记录与 EVENT 投递快照保留天数；workflowRetentionClean 清理</summary>
    public int WorkflowTriggerRecordDays { get; set; } = 90;

    /// <summary>工作流已完成事件等待记录保留天数；workflowRetentionClean 清理</summary>
    public int WorkflowEventWaitDays { get; set; } = 30;

    /// <summary>已删除技能版本快照的 OSS 字节回收宽限天数；skillRecycle 清理</summary>
    public int SkillGraceDays { get; set; } = 7;

    /// <summary>全部保留期项（键名 → 天数），供启动期校验与诊断端点统一遍历</summary>
    public IReadOnlyList<(string Key, int Days)> Enumerate() =>
    [
        (nameof(OperLogDays), OperLogDays),
        (nameof(LoginLogDays), LoginLogDays),
        (nameof(JobLogDays), JobLogDays),
        (nameof(AiChatSessionDays), AiChatSessionDays),
        (nameof(AiAgentRunDays), AiAgentRunDays),
        (nameof(DocumentRecycleDays), DocumentRecycleDays),
        (nameof(DocumentAccessLogDays), DocumentAccessLogDays),
        (nameof(WorkflowTriggerRecordDays), WorkflowTriggerRecordDays),
        (nameof(WorkflowEventWaitDays), WorkflowEventWaitDays),
        (nameof(SkillGraceDays), SkillGraceDays),
    ];
}
