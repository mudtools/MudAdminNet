using MudAdmin.Api.Contracts.AI;

namespace MudAdmin.Application.AI.Ports;

/// <summary>工具并发能力分类：决定工具洋葱最内层并发门的隔离粒度。</summary>
public enum AiToolCapability
{
    /// <summary>只读数据访问（受 MaxParallelReadOnly 信号量并发上限约束）。</summary>
    ReadOnly,

    /// <summary>写入或修改业务数据（与其它写/执行/网络类共用单飞串行门）。</summary>
    WritesFiles,

    /// <summary>执行代码或脚本（共用单飞串行门）。</summary>
    ExecutesCode,

    /// <summary>出站网络访问（共用单飞串行门）。</summary>
    Network
}

/// <summary>
/// AI 工具元数据（docs/需求说明-05-AI.md）：
/// <see cref="ToolKey"/> 是跨来源的稳定授权键；<see cref="RequiresGrant"/>=true 表示业务或 MCP 工具，
/// 默认不授权、超管始终可见；false 表示内置无害工具，对所有登录用户可见。
/// </summary>
/// <param name="Name">工具函数名（运行时调用标识）。</param>
/// <param name="DisplayName">工具显示名（面向使用者的产品名称，未登记时回退为函数名）。</param>
/// <param name="ToolKey">稳定授权键，用于目录去重、角色授权与运行时校验。</param>
/// <param name="Capability">并发能力分类（并发门隔离粒度）；为空按只读推导。</param>
public sealed record AiToolDescriptor(string Name, string DisplayName, string Description, string Source,
    string ToolKey, bool RequiresGrant, AiToolCapability? Capability = null)
{
    /// <summary>
    /// 是否产生写副作用（ask 模式硬过滤、自动运行白名单收敛）：由 <see cref="Capability"/> 单一事实源推导，
    /// 只有 <see cref="AiToolCapability.WritesFiles"/> 为 true；执行/网络类不视为写数据。
    /// </summary>
    public bool WritesData => GetEffectiveCapability() == AiToolCapability.WritesFiles;

    /// <summary>来源分组键（如 MCP 服务 ID；其余来源为空）。</summary>
    public string? GroupKey { get; init; }

    /// <summary>来源分组展示名（如 MCP 服务名称；其余来源为空）。</summary>
    public string? GroupName { get; init; }

    /// <summary>展示用效果类型（取值见 <see cref="AiToolEffectKinds"/>，未归类为 <c>unspecified</c>）。</summary>
    public string EffectKind { get; init; } = AiToolEffectKinds.Unspecified;

    /// <summary>生效并发能力：显式声明优先，未声明时按只读推导。</summary>
    public AiToolCapability GetEffectiveCapability() => Capability ?? AiToolCapability.ReadOnly;
}

/// <summary>
/// 工具目录（元数据侧）：把内置 AIFunction、业务只读工具与外部 MCP 工具归一为同一份清单，
/// 供管理端列表与运行时过滤共用（唯一口径）。实现见 <c>MudAdmin.AI.AiToolCatalog</c>。
/// </summary>
public interface IAiToolCatalog
{
    /// <summary>列出全部工具（含需授权工具，供管理端展示）</summary>
    Task<IReadOnlyList<AiToolDescriptor>> ListAsync(CancellationToken ct = default);
}
