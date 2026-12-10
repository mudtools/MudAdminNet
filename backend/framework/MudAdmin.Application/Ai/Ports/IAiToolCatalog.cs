namespace MudAdmin.Application.Ai.Ports;

/// <summary>
/// AI 工具元数据（docs/需求说明-05-AI.md）：
/// <see cref="ToolKey"/> 是跨来源的稳定授权键；<see cref="RequiresGrant"/>=true 表示业务或 MCP 工具，
/// 默认不授权、超管始终可见；false 表示内置无害工具，对所有登录用户可见。
/// </summary>
/// <param name="Name">工具函数名（运行时调用标识）。</param>
/// <param name="DisplayName">工具显示名（面向使用者的产品名称，未登记时回退为函数名）。</param>
/// <param name="ToolKey">稳定授权键，用于目录去重、角色授权与运行时校验。</param>
/// <param name="WritesData">是否会产生写副作用（ask 模式下被硬过滤）；MCP 与只读工具为 false。</param>
public sealed record AiToolDescriptor(string Name, string DisplayName, string Description, string Source,
    string ToolKey, bool RequiresGrant, bool WritesData = false);

/// <summary>
/// 工具目录（元数据侧）：把内置 AIFunction、业务只读工具与外部 MCP 工具归一为同一份清单，
/// 供管理端列表与运行时过滤共用（唯一口径）。实现见 <c>MudAdmin.Ai.AiToolCatalog</c>。
/// </summary>
public interface IAiToolCatalog
{
    /// <summary>列出全部工具（含需授权工具，供管理端展示）</summary>
    Task<IReadOnlyList<AiToolDescriptor>> ListAsync(CancellationToken ct = default);
}
