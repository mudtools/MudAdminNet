using System.Net.Http.Json;
using System.Text.Json;

namespace MudAdmin.IntegrationTests.Testing;

/// <summary>
/// AI 知识库端到端的 HTTP 片段：智能体草稿/发布与对话请求构造，供 Agentic 检索与声明过滤用例共用。
/// </summary>
internal static class AiKnowledgeE2EHttp
{
    public static int Code(JsonElement root) => root.GetProperty("code").GetInt32();

    public static JsonElement Data(JsonElement root) => root.GetProperty("data");

    public static async Task<JsonElement> GetJson(HttpClient client, string url)
    {
        using var response = await client.GetAsync(url);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    public static async Task<JsonElement> PostJson(HttpClient client, string url, object body)
    {
        using var response = await client.PostAsJsonAsync(url, body);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    public static async Task<JsonElement> PutJson(HttpClient client, string url, object body)
    {
        using var response = await client.PutAsJsonAsync(url, body);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    /// <summary>
    /// 创建并发布绑定指定知识库的智能体，返回智能体主键。
    /// <paramref name="toolNames"/> 对应管理端「技能」页勾选的工具名：发布快照的 ToolNames
    /// 是运行期唯一挂载白名单，未声明即整轮无工具可用；<paramref name="agenticDepth"/>
    /// 为检索深度档位（low/medium/high），缺失按 medium。
    /// </summary>
    public static async Task<long> CreateAndPublishAgentAsync(HttpClient client, string agentKey,
        long[] knowledgeIds, IReadOnlyList<string>? toolNames = null, string? agenticDepth = null)
    {
        var draft = await PostJson(client, "ai/agent/draft", new
        {
            agentKey,
            name = $"端到端助手-{agentKey}",
            visibleDomains = "admin",
            config = new
            {
                mode = "single",
                modelKey = AiKnowledgeE2ESeeding.ModelKey,
                prompt = new { promptKey = "e2e_prompt", version = 1 },
                knowledge = new { recallEnabled = true, retrievalMode = "agentic", ids = knowledgeIds, agenticDepth = (object?)agenticDepth },
                skills = toolNames is null ? null : new { toolNames },
            },
        });
        Assert.Equal(200, Code(draft));
        var data = Data(draft);
        // 超出 JS 安全整数的 long 主键对外统一为字符串（JsonDefaults.Web 约定）
        var agentId = long.Parse(data.GetProperty("agentId").GetString()!,
            System.Globalization.CultureInfo.InvariantCulture);
        var agentVersionId = long.Parse(data.GetProperty("agentVersionId").GetString()!,
            System.Globalization.CultureInfo.InvariantCulture);

        var publish = await PutJson(client, $"ai/agent/{agentId}/publish", new
        {
            agentVersionId,
            version = 1,
        });
        Assert.True(Code(publish) == 200, publish.ToString());
        return agentId;
    }

    /// <summary>构造 read_chunk 工具入参（documentId + chunkId）。</summary>
    public static Dictionary<string, object?> ChunkArgs(long documentId, long chunkId)
        => new() { ["documentId"] = documentId, ["chunkId"] = chunkId };

    /// <summary>向已发布智能体发起一轮非流式对话。</summary>
    public static async Task<JsonElement> ChatAsync(HttpClient client, long agentId, string question)
    {
        var reply = await PostJson(client, "ai/chat", new
        {
            agentId,
            messages = new[] { new { role = "user", content = question } },
        });
        Assert.True(reply.TryGetProperty("code", out var code) && code.GetInt32() == 200, reply.ToString());
        return Data(reply);
    }
}
