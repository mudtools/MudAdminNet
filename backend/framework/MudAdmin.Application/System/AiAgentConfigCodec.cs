using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Application.System;

/// <summary>智能体草稿归一与发布冻结的唯一口径。</summary>
public static class AiAgentConfigCodec
{
    public static AiAgentDraftConfig Parse(SysAiAgentDraftBo body)
    {
        AiAgentDraftConfig config;
        try
        {
            config = !string.IsNullOrWhiteSpace(body.ConfigJson)
                ? DeserializeDraft(body.ConfigJson)
                : body.Config ?? throw new ServiceException("智能体配置不能为空");
        }
        catch (JsonException ex)
        {
            throw new ServiceException($"智能体配置 JSON 不合法：{ex.Message}");
        }

        return Normalize(config, body.KnowledgeIds);
    }

    public static (string Json, string Hash) SerializeDraft(AiAgentDraftConfig config)
    {
        var json = AiAgentConfigJson.Serialize(WithoutReferences(Normalize(config, config.Knowledge?.Ids)));
        return (json, AiAgentConfigJson.ComputeHash(json));
    }

    public static (string Json, string Hash) SerializeDraft(AiAgentDraftConfig config,
        AiAgentPromptSnapshot? frozenPrompt)
    {
        var normalized = Normalize(config, config.Knowledge?.Ids);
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
        var config = WithoutReferences(Normalize(draft, draft.Knowledge?.Ids));
        var snapshot = new AiAgentSnapshot(
            config.Mode,
            config.ModelKey,
            prompt,
            config.Parameters ?? new AiAgentModelParameters(),
            config.Knowledge ?? new AiAgentKnowledgeConfig(),
            config.Skills ?? new AiAgentSkillsConfig(),
            config.Orchestration ?? new AiAgentOrchestrationConfig(),
            config.Basic ?? new AiAgentBasicConfig(),
            config.Governance);
        var json = AiAgentConfigJson.Serialize(snapshot);
        return (json, AiAgentConfigJson.ComputeHash(json));
    }

    public static AiAgentPromptSnapshot? GetFrozenPrompt(string json)
    {
        try
        {
            var snapshot = AiAgentConfigJson.Deserialize<AiAgentSnapshot>(json);
            return string.IsNullOrEmpty(snapshot.Prompt?.Content) ? null : snapshot.Prompt;
        }
        catch (JsonException)
        {
            return null;
        }
    }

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
            var reference = DeserializeDraft(json).Prompt;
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

    private static AiAgentDraftConfig DeserializeDraft(string json)
    {
        if (GetFrozenPrompt(json) is null)
        {
            return AiAgentConfigJson.Deserialize<AiAgentDraftConfig>(json);
        }

        var node = JsonNode.Parse(json) as JsonObject
                   ?? throw new JsonException("智能体配置必须是 JSON 对象");
        var prompt = node["prompt"] as JsonObject;
        prompt?.Remove("content");
        return AiAgentConfigJson.Deserialize<AiAgentDraftConfig>(node.ToJsonString());
    }

    /// <summary>
    /// 知识库与 MCP 服务引用只以归一关系表为唯一真相：持久化配置 JSON（草稿与发布快照）不写这两类 ID，
    /// 读取方统一从关系表回填。
    /// </summary>
    private static AiAgentDraftConfig WithoutReferences(AiAgentDraftConfig config)
        => config with
        {
            Knowledge = config.Knowledge is null ? null : config.Knowledge with { Ids = null },
            Skills = config.Skills is null ? null : config.Skills with { McpServerIds = null }
        };

    private static AiAgentDraftConfig Normalize(AiAgentDraftConfig config, IReadOnlyList<long>? knowledgeIds)
    {
        var mode = config.Mode?.Trim().ToLowerInvariant() ?? "single";
        if (mode != "single")
        {
            throw new ServiceException("智能体编排模式只支持 single");
        }

        var modelKey = config.ModelKey?.Trim() ?? string.Empty;
        SysAiModel.ValidateModelKey(modelKey);
        if (config.Prompt is null)
        {
            throw new ServiceException("智能体必须引用提示词");
        }
        var promptKey = SysAiPrompt.NormalizeKey(config.Prompt.PromptKey);
        // 平台槽位是"平台内部指令"，与智能体提示词物理分离：混用会形成双权威（PRD-12 §12）
        if (AiPromptSlots.IsSlot(promptKey))
        {
            throw new ServiceException($"提示词'{promptKey}'是平台槽位，不能作为智能体提示词引用");
        }
        if (config.Prompt.Version is < 1)
        {
            throw new ServiceException("提示词版本必须大于零");
        }

        var parameters = NormalizeParameters(config.Parameters ?? new AiAgentModelParameters());
        var knowledge = NormalizeKnowledge(config.Knowledge ?? new AiAgentKnowledgeConfig(), knowledgeIds);
        var skills = NormalizeSkills(config.Skills ?? new AiAgentSkillsConfig());
        var orchestration = config.Orchestration ?? new AiAgentOrchestrationConfig();
        if (orchestration.MaxMessages is < 1 or > 200)
        {
            throw new ServiceException("上下文中消息条数必须在 1–200 之间");
        }
        if (orchestration.MaxContextChars is < 1_000 or > 1_000_000)
        {
            throw new ServiceException("上下文字符预算必须在 1000–1000000 之间");
        }

        return new AiAgentDraftConfig(mode, modelKey, new AiAgentPromptReference(promptKey, config.Prompt.Version),
            parameters, knowledge, skills, orchestration, NormalizeBasic(config.Basic ?? new AiAgentBasicConfig()),
            NormalizeGovernance(config.Governance));
    }

    /// <summary>治理配置归一：快照缺失视为允许；发布体检验证锁定语义不在此处（执行侧单点校验）。</summary>
    private static AiAgentGovernanceConfig NormalizeGovernance(AiAgentGovernanceConfig? governance)
        => governance ?? new AiAgentGovernanceConfig();

    private static AiAgentModelParameters NormalizeParameters(AiAgentModelParameters parameters)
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

    private static AiAgentKnowledgeConfig NormalizeKnowledge(AiAgentKnowledgeConfig knowledge,
        IReadOnlyList<long>? knowledgeIds)
    {
        var sourceIds = knowledgeIds ?? knowledge.Ids ?? [];
        if (sourceIds.Count > 100)
        {
            throw new ServiceException("单个智能体最多引用 100 个知识库");
        }
        if (sourceIds.Any(id => id <= 0))
        {
            throw new ServiceException("知识库标识必须大于零");
        }
        var ids = sourceIds.Distinct().Order().ToArray();
        if (knowledge.TopK is < 1 or > 50)
        {
            throw new ServiceException("TopK 必须在 1–50 之间");
        }
        if (!double.IsFinite(knowledge.Threshold) || knowledge.Threshold is < 0 or > 1)
        {
            throw new ServiceException("知识相似度阈值必须在 0–1 之间");
        }
        if (knowledge.NoHitReply?.Length > 2_000)
        {
            throw new ServiceException("无命中回复不能超过 2000 个字符");
        }
        var rerankModelKey = knowledge.RerankModelKey?.Trim();
        if (string.IsNullOrEmpty(rerankModelKey))
        {
            rerankModelKey = null;
        }
        else
        {
            // 只校验标识格式；模型是否存在/类型是否为 Rerank 由检索期裁决并降级。
            SysAiModel.ValidateModelKey(rerankModelKey);
        }

        return knowledge with
        {
            NoHitReply = string.IsNullOrWhiteSpace(knowledge.NoHitReply) ? null : knowledge.NoHitReply,
            Ids = ids.Length == 0 ? null : ids,
            RerankModelKey = rerankModelKey
        };
    }

    private static AiAgentSkillsConfig NormalizeSkills(AiAgentSkillsConfig skills)
        => skills with
        {
            ToolNames = NormalizeNames(skills.ToolNames, 100, 100, "工具"),
            McpServerIds = NormalizeMcpServerIds(skills.McpServerIds)
        };

    private static string[]? NormalizeMcpServerIds(IReadOnlyList<string>? values)
    {
        if (values is null)
        {
            return null;
        }
        if (values.Count > 100)
        {
            throw new ServiceException("MCP 服务最多 100 项");
        }
        var ids = new List<long>(values.Count);
        foreach (var value in values)
        {
            if (string.IsNullOrWhiteSpace(value)
                || !long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0)
            {
                throw new ServiceException("MCP 服务标识必须是大于零的整数字符串");
            }
            ids.Add(id);
        }
        var normalized = ids.Distinct().Order().Select(id => id.ToString(CultureInfo.InvariantCulture)).ToArray();
        return normalized.Length == 0 ? null : normalized;
    }

    private static string[]? NormalizeNames(IReadOnlyList<string>? values, int maxCount,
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

    private static AiAgentBasicConfig NormalizeBasic(AiAgentBasicConfig basic)
    {
        if (basic.OpenScript?.Length > 2_000)
        {
            throw new ServiceException("开场白不能超过 2000 个字符");
        }
        var questions = NormalizeNames(basic.OpenQuestions, 20, 500, "开场问题");
        var commands = NormalizeNames(basic.Commands, 20, 100, "快捷命令");
        if (basic.BackgroundImg?.Length > 500)
        {
            throw new ServiceException("背景图地址不能超过 500 个字符");
        }
        if (basic.QuestionRecommend?.Prompt?.Length > 2_000)
        {
            throw new ServiceException("问题推荐提示词不能超过 2000 个字符");
        }
        return basic with
        {
            OpenQuestions = questions,
            Commands = commands,
            QuestionRecommend = basic.QuestionRecommend is null
                ? null : basic.QuestionRecommend with { Prompt = basic.QuestionRecommend.Prompt }
        };
    }
}
