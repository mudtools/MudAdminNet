using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Modules.AiOrchestration.Domain;

/// <summary>
/// 内置智能体模板（sys_ai_agent_template）：Seeding 声明的编排模板。
/// <para>
/// 模板与用户草稿解耦：模板只用于「套用为草稿」，不直接运行、不入 <c>/mcp</c>；
/// 随产品版本升级由种子幂等同步（模板行固定 ID 段），草稿复制后互不影响。
/// </para>
/// <para>
/// 版本快照集中在 <see cref="ConfigJson"/>（模型建议 / 提示词 / 工具选择 / 采样 / 检索配置），
/// 与 <see cref="DslJson"/> 的 Workflow 一起构成「从模板创建」的完整输入。
/// </para>
/// </summary>
public class SysAiAgentTemplate : ConcurrencyEntity, IAggregateRoot
{
    /// <summary>模板键最大长度</summary>
    public const int TemplateKeyMaxLength = 64;

    /// <summary>名称最大长度</summary>
    public const int NameMaxLength = 100;

    /// <summary>画布分类最大长度</summary>
    public const int CanvasCategoryMaxLength = 50;

    /// <summary>描述最大长度</summary>
    public const int DescriptionMaxLength = 500;

    /// <summary>主键（应用侧雪花）</summary>
    public long Id { get; set; }

    /// <summary>模板键（全局唯一，种子幂等匹配键）</summary>
    public string TemplateKey { get; set; } = string.Empty;

    /// <summary>模板名称</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>画布分类（前端分组展示）</summary>
    public string CanvasCategory { get; set; } = string.Empty;

    /// <summary>模板说明</summary>
    public string? Description { get; set; }

    /// <summary>编排模式：config / graph</summary>
    public string OrchestrationMode { get; set; } = "config";

    /// <summary>Workflow DSL JSON（graph 模板非空；config 模板为空）</summary>
    public string? DslJson { get; set; }

    /// <summary>版本快照 JSON（模型建议/提示词/工具选择/采样/检索配置）</summary>
    public string ConfigJson { get; set; } = string.Empty;

    /// <summary>是否演示数据：仅安装勾选演示或管理端导入时落库</summary>
    public bool Demo { get; set; }
}
