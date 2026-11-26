using System.Text.Json;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Application.System;

/// <summary>智能体草稿归一与发布冻结的唯一口径。</summary>
internal static class AiAgentConfigCodec
{
    public static AiAgentDraftConfig Parse(SysAiAgentDraftBo body)
    {
        AiAgentDraftConfig config;
        try
        {
            config = !string.IsNullOrWhiteSpace(body.ConfigJson)
                ? AiAgentConfigJson.Deserialize<AiAgentDraftConfig>(body.ConfigJson)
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
        var json = AiAgentConfigJson.Serialize(Normalize(config, config.Knowledge?.Ids));
        return (json, AiAgentConfigJson.ComputeHash(json));
    }

    public static (string Json, string Hash) Freeze(AiAgentDraftConfig draft, SysAiPrompt prompt)
    {
        var config = Normalize(draft, draft.Knowledge?.Ids);
        var snapshot = new AiAgentSnapshot(
            config.Mode,
            config.ModelKey,
            new AiAgentPromptSnapshot(prompt.PromptKey, prompt.Version ?? 1, prompt.Content),
            config.Parameters ?? new AiAgentModelParameters(),
            config.Knowledge is null
                ? new AiAgentKnowledgeConfig()
                : config.Knowledge with { Ids = null },
            config.Skills ?? new AiAgentSkillsConfig(),
            config.Orchestration ?? new AiAgentOrchestrationConfig(),
            config.Basic ?? new AiAgentBasicConfig());
        var json = AiAgentConfigJson.Serialize(snapshot);
        return (json, AiAgentConfigJson.ComputeHash(json));
    }

    private static AiAgentDraftConfig Normalize(AiAgentDraftConfig config, IReadOnlyList<long>? knowledgeIds)
    {
        var mode = config.Mode?.Trim().ToLowerInvariant() ?? "single";
        if (mode != "single")
        {
            throw new ServiceException("M1 仅支持 single 编排模式");
        }

        var modelKey = config.ModelKey?.Trim() ?? string.Empty;
        SysAiModel.ValidateModelKey(modelKey);
        if (config.Prompt is null)
        {
            throw new ServiceException("智能体必须引用提示词");
        }
        var promptKey = SysAiPrompt.NormalizeKey(config.Prompt.PromptKey);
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
            parameters, knowledge, skills, orchestration, NormalizeBasic(config.Basic ?? new AiAgentBasicConfig()));
    }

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
        var ids = (knowledgeIds ?? knowledge.Ids ?? []).Where(id => id > 0).Distinct().ToArray();
        if (ids.Length > 100)
        {
            throw new ServiceException("单个智能体最多引用 100 个知识库");
        }
        var recall = knowledge.Recall?.Trim().ToLowerInvariant() ?? "auto";
        if (recall is not ("auto" or "always" or "off"))
        {
            throw new ServiceException("知识召回模式只支持 auto/always/off");
        }
        if (knowledge.TopK is < 1 or > 50)
        {
            throw new ServiceException("TopK 必须在 1–50 之间");
        }
        if (!double.IsFinite(knowledge.Threshold) || knowledge.Threshold is < 0 or > 1)
        {
            throw new ServiceException("知识相似度阈值必须在 0–1 之间");
        }
        if (!string.IsNullOrWhiteSpace(knowledge.RerankModelKey))
        {
            SysAiModel.ValidateModelKey(knowledge.RerankModelKey);
        }
        if (knowledge.NoHitReply?.Length > 2_000)
        {
            throw new ServiceException("无命中回复不能超过 2000 个字符");
        }

        return knowledge with
        {
            Recall = recall,
            RerankModelKey = string.IsNullOrWhiteSpace(knowledge.RerankModelKey)
                ? null : knowledge.RerankModelKey.Trim(),
            NoHitReply = string.IsNullOrWhiteSpace(knowledge.NoHitReply) ? null : knowledge.NoHitReply,
            Ids = ids.Length == 0 ? null : ids
        };
    }

    private static AiAgentSkillsConfig NormalizeSkills(AiAgentSkillsConfig skills)
        => skills with
        {
            ToolNames = NormalizeNames(skills.ToolNames, 100, "工具"),
            McpServerIds = NormalizeNames(skills.McpServerIds, 100, "MCP 服务")
        };

    private static IReadOnlyList<string>? NormalizeNames(IReadOnlyList<string>? values, int maxLength, string label)
    {
        if (values is null)
        {
            return null;
        }
        var normalized = values.Where(value => !string.IsNullOrWhiteSpace(value))
            .Select(value => value.Trim())
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        if (normalized.Length > maxLength || normalized.Any(value => value.Length > 100))
        {
            throw new ServiceException($"{label}标识数量或长度超出限制");
        }
        return normalized.Length == 0 ? null : normalized;
    }

    private static AiAgentBasicConfig NormalizeBasic(AiAgentBasicConfig basic)
    {
        if (basic.OpenScript?.Length > 2_000)
        {
            throw new ServiceException("开场白不能超过 2000 个字符");
        }
        var questions = NormalizeNames(basic.OpenQuestions, 20, "开场问题");
        if (questions?.Any(value => value.Length > 500) == true)
        {
            throw new ServiceException("开场问题不能超过 500 个字符");
        }
        var commands = NormalizeNames(basic.Commands, 20, "快捷命令");
        if (commands?.Any(value => value.Length > 100) == true)
        {
            throw new ServiceException("快捷命令不能超过 100 个字符");
        }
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
