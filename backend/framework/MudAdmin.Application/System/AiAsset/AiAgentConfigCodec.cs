using System.Text.Json;
using MudAdmin.Application.System;
using System.Text.Json.Nodes;
using MudAdmin.Application.System;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.System;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Application.System;
using MudAdmin.Domain.System;
using MudAdmin.Application.System;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.Application.System;

namespace MudAdmin.Application.System;

/// <summary>
/// 智能体草稿归一与发布冻结的唯一口径（对外门面，保持既有调用签名；实现拆在 AiAsset 目录）。
/// </summary>
public static class AiAgentConfigCodec
{
    /// <summary>
    /// 解析草稿/快照入参。<paramref name="subAgentIds"/> / <paramref name="skillVersionIds"/> 用于发布体检等
    /// "从关系表回填"的读取场景：快照 JSON 已剥离这两类 ID，此时允许暂时为空，
    /// 缺失引用由 <c>AiAgentPublishValidator</c> 统一转为阻断诊断；草稿入参不传该参数，空引用仍按非法处理。
    /// 两类引用相互独立，可只回填其中一类，未回填的一类仍按草稿入参语义处理。
    /// </summary>
    public static AiAgentDraftConfig Parse(SysAiAgentDraftBo body, IReadOnlyList<long>? subAgentIds = null,
        IReadOnlyList<long>? skillVersionIds = null)
    {
        AiAgentDraftConfig config;
        try
        {
            config = !string.IsNullOrWhiteSpace(body.ConfigJson)
                ? AiAgentConfigJsonCodec.DeserializeDraft(body.ConfigJson)
                : body.Config ?? throw new ServiceException("智能体配置不能为空");
        }
        catch (JsonException ex)
        {
            throw new ServiceException($"智能体配置 JSON 不合法：{ex.Message}");
        }

        // 两类引用来源各自独立：快照回填可只覆盖其中一组，未回填的一组不得被推断成回填语义
        return AiAgentConfigNormalizer.Normalize(config, new AiAgentReferenceInput(
            body.KnowledgeIds,
            subAgentIds,
            subAgentIds is not null ? AiAgentReferenceOrigin.SnapshotBackfill : AiAgentReferenceOrigin.Draft,
            skillVersionIds,
            skillVersionIds is not null ? AiAgentReferenceOrigin.SnapshotBackfill : AiAgentReferenceOrigin.Draft));
    }

    public static (string Json, string Hash) SerializeDraft(AiAgentDraftConfig config)
    {
        var json = AiAgentConfigJson.Serialize(AiAgentConfigJsonCodec.WithoutReferences(
            AiAgentConfigNormalizer.Normalize(config, DraftReferences(config.Knowledge?.Ids))));
        return (json, AiAgentConfigJson.ComputeHash(json));
    }

    public static (string Json, string Hash) SerializeDraft(AiAgentDraftConfig config,
        AiAgentPromptSnapshot? frozenPrompt)
    {
        var normalized = AiAgentConfigNormalizer.Normalize(config,
            DraftReferences(config.Knowledge?.Ids));
        var (json, hash) = SerializeDraft(normalized);
        if (frozenPrompt is null || normalized.Prompt is null
            || !string.Equals(normalized.Prompt.PromptKey, frozenPrompt.PromptKey, StringComparison.Ordinal)
            || normalized.Prompt.Version != frozenPrompt.Version)
        {
            return (json, hash);
        }

        var node = JsonNode.Parse(json) as JsonObject
                   ?? throw new ServiceException("智能体配置必须是 JSON 对象");
        var prompt = node["prompt"] as JsonObject ?? new JsonObject();
        prompt["content"] = frozenPrompt.Content;
        node["prompt"] = prompt;
        json = node.ToJsonString();
        return (json, AiAgentConfigJson.ComputeHash(json));
    }

    public static (string Json, string Hash) Freeze(AiAgentDraftConfig draft, SysAiPrompt prompt)
        => Freeze(draft, new AiAgentPromptSnapshot(prompt.PromptKey, prompt.Version ?? 1, prompt.Content));

    public static (string Json, string Hash) Freeze(AiAgentDraftConfig draft, AiAgentPromptSnapshot prompt)
    {
        var config = AiAgentConfigJsonCodec.WithoutReferences(
            AiAgentConfigNormalizer.Normalize(draft, DraftReferences(draft.Knowledge?.Ids)));
        var snapshot = new AiAgentSnapshot(
            config.Mode,
            config.ModelKey,
            prompt,
            config.Parameters ?? new AiAgentModelParameters(),
            config.Knowledge ?? new AiAgentKnowledgeConfig(),
            config.Skills ?? new AiAgentSkillsConfig(),
            config.Orchestration ?? new AiAgentOrchestrationConfig(),
            config.Basic ?? new AiAgentBasicConfig(),
            config.Governance,
            // graph 模式的运行契约必须冻结进快照，否则运行期会静默回落到 config 模式
            config.OrchestrationMode ?? AiOrchestrationModes.Config,
            config.Workflow);
        var json = AiAgentConfigJson.Serialize(snapshot);
        return (json, AiAgentConfigJson.ComputeHash(json));
    }

    public static AiAgentPromptSnapshot? GetFrozenPrompt(string json)
        => AiAgentConfigJsonCodec.TryGetFrozenPrompt(json, out var prompt) ? prompt : null;

    /// <summary>
    /// 不抛地读取配置里的提示词引用（引用读模型专用）：
    /// 发布/归档快照返回冻结的 (key, version)，草稿返回 (key, 锁定版本)，畸形 JSON 返回 false。
    /// </summary>
    public static bool TryGetPromptReference(string? json, out string promptKey, out int? pinnedVersion)
    {
        promptKey = string.Empty;
        pinnedVersion = null;
        if (string.IsNullOrWhiteSpace(json))
        {
            return false;
        }

        var frozen = GetFrozenPrompt(json);
        if (frozen is not null && !string.IsNullOrWhiteSpace(frozen.PromptKey))
        {
            promptKey = frozen.PromptKey.Trim();
            pinnedVersion = frozen.Version;
            return true;
        }

        try
        {
            var reference = AiAgentConfigJsonCodec.DeserializeDraft(json).Prompt;
            if (reference is null || string.IsNullOrWhiteSpace(reference.PromptKey))
            {
                return false;
            }

            promptKey = reference.PromptKey.Trim();
            pinnedVersion = reference.Version;
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>
    /// 不抛地读取配置的编排摘要（列表/卡片展示用）：返回编排模式与图节点数。
    /// 草稿与发布快照均在顶层携带 <c>orchestrationMode</c>/<c>workflow</c>；畸形 JSON 按 config 与 0 处理。
    /// </summary>
    public static bool TryGetOrchestrationSummary(string? json, out string orchestrationMode, out int workflowNodeCount)
    {
        orchestrationMode = AiOrchestrationModes.Config;
        workflowNodeCount = 0;
        if (string.IsNullOrWhiteSpace(json))
        {
            return false;
        }

        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            if (document.RootElement.TryGetProperty("orchestrationMode", out var mode)
                && mode.ValueKind == JsonValueKind.String
                && !string.IsNullOrWhiteSpace(mode.GetString()))
            {
                orchestrationMode = AiOrchestrationModes.Normalize(mode.GetString());
            }

            if (document.RootElement.TryGetProperty("workflow", out var workflow)
                && workflow.ValueKind == JsonValueKind.Object
                && workflow.TryGetProperty("nodes", out var nodes)
                && nodes.ValueKind == JsonValueKind.Array)
            {
                workflowNodeCount = nodes.GetArrayLength();
            }

            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>
    /// 采样参数取值范围校验（发布与运行期共用唯一口径）：
    /// Temperature 0–2、TopP (0,1]、MaxOutputTokens 1–1000000；null 表示使用模型资产默认值。
    /// </summary>
    public static AiAgentModelParameters NormalizeParameters(AiAgentModelParameters parameters)
        => AiAgentConfigNormalizer.NormalizeParameters(parameters);

    /// <summary>序列化与冻结只处理配置自身声明，引用来源固定为草稿入参。</summary>
    private static AiAgentReferenceInput DraftReferences(IReadOnlyList<long>? knowledgeIds)
        => new(KnowledgeIds: knowledgeIds);
}
