using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Domain.AI;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Application.System.AiAsset.Normalize;

/// <summary>草稿配置顶层归一编排，并集中采样参数与名称列表两条公共校验口径。</summary>
internal static class AiAgentConfigNormalizer
{
    /// <summary>
    /// 解析草稿/快照入参。引用来源由 <see cref="AiAgentReferenceInput"/> 显式给出：
    /// 快照回填允许子智能体/技能为空（交由 <c>AiAgentPublishValidator</c> 出阻断诊断），
    /// 草稿入参的空引用直接按非法处理。
    /// </summary>
    internal static AiAgentDraftConfig Normalize(AiAgentDraftConfig config,
        AiAgentReferenceInput references)
    {
        var mode = AiAgentModes.Normalize(config.Mode)
                   ?? throw new ServiceException($"智能体编排模式只支持 {AiAgentModes.SingleAgent}、{AiAgentModes.Hierarchical}");

        var modelKey = config.ModelKey?.Trim() ?? string.Empty;
        SysAiModel.ValidateModelKey(modelKey);
        if (config.Prompt is null)
        {
            throw new ServiceException("智能体必须引用提示词");
        }
        var promptKey = SysAiPrompt.NormalizeKey(config.Prompt.PromptKey);
        // 平台槽位是"平台内部指令"，与智能体提示词物理分离：混用会形成双权威
        if (AiPromptSlots.IsSlot(promptKey))
        {
            throw new ServiceException($"提示词'{promptKey}'是平台槽位，不能作为智能体提示词引用");
        }
        if (config.Prompt.Version is < 1)
        {
            throw new ServiceException("提示词版本必须大于零");
        }

        var parameters = NormalizeParameters(config.Parameters ?? new AiAgentModelParameters());
        var knowledge = AiAgentKnowledgeNormalizer.Normalize(
            config.Knowledge ?? new AiAgentKnowledgeConfig(), references.KnowledgeIds);
        var skills = AiAgentSkillsNormalizer.Normalize(
            config.Skills ?? new AiAgentSkillsConfig(), references.SkillOrigin, references.SkillVersionIds);
        var orchestration = AiAgentOrchestrationNormalizer.Normalize(
            config.Orchestration ?? new AiAgentOrchestrationConfig(), mode, references.SubAgentOrigin,
            references.SubAgentIds);

        // 编排模式与图 DSL 是 graph 模式的运行契约，必须在归一后原样带出（保存与发布共用本方法）；
        // 编译器校验在发布体检阶段由模块端口执行，这里只做取值合法性把关。
        var orchestrationMode = AiOrchestrationModes.Normalize(config.OrchestrationMode);
        if (!AiOrchestrationModes.All.Contains(orchestrationMode, StringComparer.Ordinal))
        {
            throw new ServiceException($"智能体编排模式只支持 {AiOrchestrationModes.Config}、{AiOrchestrationModes.Graph}");
        }
        if (orchestrationMode == AiOrchestrationModes.Graph && config.Workflow is null)
        {
            throw new ServiceException("声明式编排（graph）必须提供 Workflow 图 DSL");
        }

        var workflow = orchestrationMode == AiOrchestrationModes.Graph ? config.Workflow : null;
        return new AiAgentDraftConfig(mode, modelKey, new AiAgentPromptReference(promptKey, config.Prompt.Version),
            parameters, knowledge, skills, orchestration,
            AiAgentBasicNormalizer.Normalize(config.Basic ?? new AiAgentBasicConfig()),
            AiAgentOrchestrationNormalizer.NormalizeGovernance(config.Governance),
            orchestrationMode, workflow);
    }

    /// <summary>
    /// 采样参数取值范围校验（发布与运行期共用唯一口径）：
    /// Temperature 0–2、TopP (0,1]、MaxOutputTokens 1–1000000；null 表示使用模型资产默认值。
    /// </summary>
    internal static AiAgentModelParameters NormalizeParameters(AiAgentModelParameters parameters)
    {
        if (parameters.Temperature is { } temperature && (!double.IsFinite(temperature) || temperature is < 0 or > 2))
        {
            throw new ServiceException("Temperature 必须在 0–2 之间");
        }
        if (parameters.TopP is { } topP && (!double.IsFinite(topP) || topP is <= 0 or > 1))
        {
            throw new ServiceException("TopP 必须在 (0,1] 之间");
        }
        if (parameters.MaxOutputTokens is <= 0 or > 1_000_000)
        {
            throw new ServiceException("MaxOutputTokens 必须在 1–1000000 之间");
        }
        return parameters;
    }

    /// <summary>名称列表归一：去空白、去重（Ordinal），空集合回落 null。</summary>
    internal static string[]? NormalizeNames(IReadOnlyList<string>? values, int maxCount,
        int maxItemLength, string label)
    {
        if (values is null)
        {
            return null;
        }
        if (values.Count > maxCount)
        {
            throw new ServiceException($"{label}最多 {maxCount} 项");
        }
        if (values.Any(value => value is null || value.Length > maxItemLength))
        {
            throw new ServiceException($"{label}单项不能超过 {maxItemLength} 个字符");
        }
        var normalized = values.Where(value => !string.IsNullOrWhiteSpace(value))
            .Select(value => value.Trim())
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        return normalized.Length == 0 ? null : normalized;
    }
}
