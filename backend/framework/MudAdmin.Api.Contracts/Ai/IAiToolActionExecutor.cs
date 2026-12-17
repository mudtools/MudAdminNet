namespace MudAdmin.Api.Contracts.Ai;

/// <summary>
/// 提案执行器端口：每种「提议 + 确认」写工具一个实现，按 <see cref="ToolKey"/> 路由。
/// 只由用户确认端点调用；AI 适配器不得直接调用执行器（模型只能提议）。
/// </summary>
public interface IAiToolActionExecutor
{
    /// <summary>本执行器负责的工具键（business:xxx）</summary>
    string ToolKey { get; }

    /// <summary>确认执行：入参为提案载荷 JSON，返回用户可见的执行结果摘要</summary>
    Task<AiToolActionResult> ExecuteAsync(string payloadJson, CancellationToken ct = default);
}

/// <summary>提案执行结果（用户可见文案 + 可选业务单号，用于卡片回执与审计）。</summary>
public sealed record AiToolActionResult(bool Success, string Message, string? BillCode = null);
