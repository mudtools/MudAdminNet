using System.Text.Json;
using System.Text.Json.Nodes;

using MudAdmin.Api.Contracts.Ai;

namespace MudAdmin.Application.System.AiAsset;

/// <summary>
/// 草稿配置 JSON 的解析与"关系引用剥离"口径件（仅本程序集使用）。
/// </summary>
internal static class AiAgentConfigJsonCodec
{
    /// <summary>反序列化草稿/快照 JSON：已冻结快照先剥掉提示词正文，再按草稿契约读取。</summary>
    internal static AiAgentDraftConfig DeserializeDraft(string json)
    {
        if (TryGetFrozenPrompt(json, out _) is false)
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
    /// 知识库、子智能体与技能引用只以归一关系表为唯一真相：持久化配置 JSON（草稿与发布快照）不写这三类 ID，
    /// 读取方统一从关系表回填。
    /// </summary>
    internal static AiAgentDraftConfig WithoutReferences(AiAgentDraftConfig config)
        => config with
        {
            Knowledge = config.Knowledge is null ? null : config.Knowledge with { Ids = null },
            Skills = config.Skills is null
                ? null
                : config.Skills with { McpServerIds = null, SkillVersionIds = null },
            Orchestration = config.Orchestration is null
                ? null
                : config.Orchestration with { SubAgentIds = null }
        };

    /// <summary>从已冻结快照取回提示词正文；非冻结或畸形 JSON 返回 false。</summary>
    internal static bool TryGetFrozenPrompt(string json, out AiAgentPromptSnapshot prompt)
    {
        try
        {
            var snapshot = AiAgentConfigJson.Deserialize<AiAgentSnapshot>(json);
            if (!string.IsNullOrEmpty(snapshot.Prompt?.Content))
            {
                prompt = snapshot.Prompt;
                return true;
            }
        }
        catch (JsonException)
        {
            // 草稿 JSON 没有冻结正文，按未冻结处理
        }

        prompt = null!;
        return false;
    }
}
