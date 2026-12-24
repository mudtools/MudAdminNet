using System.Text.Json;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiOrchestration.Domain;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.AiOrchestration.ReadModels;

/// <summary>
/// 模板读模型（FR-E.4）：把 <c>sys_ai_agent_template</c> 行映射为管理端预览/列表 DTO，
/// 并统一 DSL 与草稿配置的解析口径，避免控制器与套用逻辑各自反序列化产生第二套规则。
/// </summary>
public static class AiAgentTemplateReadModel
{
    /// <summary>模板行 → 下发 DTO：<c>Workflow</c> 仅在 graph 模式且存在 DSL 时非空。</summary>
    public static AiAgentTemplateDto ToDto(SysAiAgentTemplate template) => new(
        template.TemplateKey,
        template.Name,
        template.CanvasCategory,
        template.Description ?? string.Empty,
        template.OrchestrationMode,
        ParseWorkflow(template),
        template.Demo);

    /// <summary>
    /// 解析模板声明的编排图：config 模板无 DSL；graph 模板缺失/畸形 DSL 视为种子数据损坏，直接拒绝下发。
    /// </summary>
    public static AiWorkflowDsl? ParseWorkflow(SysAiAgentTemplate template)
    {
        if (!string.Equals(template.OrchestrationMode, AiOrchestrationModes.Graph, StringComparison.Ordinal))
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(template.DslJson))
        {
            throw new ServiceException($"模板 {template.TemplateKey} 声明为 graph 模式但缺少编排图");
        }

        try
        {
            return AiAgentConfigJson.Deserialize<AiWorkflowDsl>(template.DslJson);
        }
        catch (JsonException ex)
        {
            throw new ServiceException($"模板 {template.TemplateKey} 的编排图不合法：{ex.Message}");
        }
    }

    /// <summary>解析模板携带的版本快照配置（模型建议/提示词/工具选择/采样/检索配置）。</summary>
    public static AiAgentDraftConfig ParseDraftConfig(SysAiAgentTemplate template)
    {
        if (string.IsNullOrWhiteSpace(template.ConfigJson))
        {
            throw new ServiceException($"模板 {template.TemplateKey} 缺少版本快照配置");
        }

        try
        {
            return AiAgentConfigJson.Deserialize<AiAgentDraftConfig>(template.ConfigJson);
        }
        catch (JsonException ex)
        {
            throw new ServiceException($"模板 {template.TemplateKey} 的版本快照配置不合法：{ex.Message}");
        }
    }
}
