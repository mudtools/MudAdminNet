using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace MudAdmin.ContractTests;

/// <summary>
/// 调度中心与 AI 助手端点门禁（docs/需求说明-01-系统基础设施.md）：
/// 1) 新增端点全部要求认证（匿名 → HTTP 200 + 业务码 401，与会话失效口径一致）；
/// 2) 路由面（OpenAPI 文档）必须存在调度中心/AI 新端点，且旧 /snail-ai 前缀已一次性移除（未发布，不做双轨）；
/// 3) 权限码由 permissions.baseline.json 精确断言，这里只覆盖"路由是否存在 + 是否要求登录"。
/// 端到端业务行为（AdoJobStore 触发、真实模型调用）依赖外部中间件，按方案放手工冒烟。
/// </summary>
public sealed class SchedulerAiEndpointTests(ApiHostFactory factory) : IClassFixture<ApiHostFactory>
{
    [Theory]
    [InlineData("GET", "/monitor/job/list")]
    [InlineData("GET", "/monitor/job/overview?hours=24")]
    [InlineData("GET", "/monitor/job/instances")]
    [InlineData("GET", "/monitor/job/executors")]
    [InlineData("GET", "/ai/config")]
    [InlineData("POST", "/ai/attachment")]
    [InlineData("GET", "/ai/model/list")]
    [InlineData("GET", "/ai/model/1")]
    [InlineData("GET", "/ai/usage/overview?days=7")]
    [InlineData("GET", "/ai/usage/records?days=7&modelKey=m1&scene=chat")]
    [InlineData("DELETE", "/ai/session/demo")]
    [InlineData("DELETE", "/ai/model/1")]
    [InlineData("GET", "/ai/auto-task/list")]
    [InlineData("GET", "/ai/auto-task/options")]
    [InlineData("GET", "/ai/auto-task/recipients?keyword=z")]
    [InlineData("POST", "/ai/auto-task/preview")]
    public async Task 新增读端点匿名访问应返回业务码401(string method, string path)
    {
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(new HttpMethod(method), path);

        using var response = await client.SendAsync(request);

        // 与 JwtBearer OnChallenge 口径一致：HTTP 200 + { code: 401 }
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(401, await ReadCodeAsync(response));
    }

    [Theory]
    [InlineData("/monitor/job/trigger", """{"name":"jobLogClean"}""")]
    [InlineData("/monitor/job/pause", """{"group":"mudadmin"}""")]
    [InlineData("/monitor/job/resume", """{"group":"mudadmin"}""")]
    [InlineData("/monitor/job/custom", """{"jobName":"任务A","executorName":"demoJobClean","triggerType":"manual"}""")]
    [InlineData("/monitor/job/custom/1761900000000000001", """{"jobName":"任务A","executorName":"demoJobClean","triggerType":"manual"}""")]
    [InlineData("/monitor/job/custom/1761900000000000001/pause", "{}")]
    [InlineData("/monitor/job/custom/1761900000000000001/resume", "{}")]
    [InlineData("/ai/chat", """{"messages":[{"role":"user","content":"hi"}]}""")]
    [InlineData("/ai/chat/stream", """{"messages":[{"role":"user","content":"hi"}]}""")]
    [InlineData("/ai/preference", """{"modelKey":"demo"}""")]
    [InlineData("/ai/model", """{"modelKey":"demo"}""")]
    [InlineData("/ai/model/changeStatus", """{"id":1,"status":"1"}""")]
    [InlineData("/ai/model/setDefault", """{"id":1}""")]
    [InlineData("/ai/model/test", """{"id":1}""")]
    [InlineData("/ai/auto-task", """{"jobName":"每日告警日报","agentId":"1","taskPrompt":"汇总告警","schedule":{"kind":"manual"},"paused":true}""")]
    [InlineData("/ai/auto-task/1761900000000000001/pause", "{}")]
    [InlineData("/ai/auto-task/1761900000000000001/resume", "{}")]
    [InlineData("/ai/auto-task/1761900000000000001/trigger", "{}")]
    public async Task 写端点匿名访问应返回业务码401(string path, string body)
    {
        using var client = factory.CreateClient();
        using var content = new StringContent(body, Encoding.UTF8, "application/json");

        using var response = await client.PostAsync(path, content);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(401, await ReadCodeAsync(response));
    }

    [Theory]
    [InlineData("get", "/monitor/job/overview")]
    [InlineData("get", "/monitor/job/instances")]
    [InlineData("post", "/monitor/job/{name}/pause")]
    [InlineData("post", "/monitor/job/{name}/resume")]
    [InlineData("get", "/monitor/job/executors")]
    [InlineData("post", "/monitor/job/custom")]
    [InlineData("put", "/monitor/job/custom/{jobId}")]
    [InlineData("delete", "/monitor/job/custom/{jobId}")]
    [InlineData("post", "/monitor/job/custom/{jobId}/pause")]
    [InlineData("post", "/monitor/job/custom/{jobId}/resume")]
    [InlineData("get", "/ai/config")]
    [InlineData("get", "/ai/usage/overview")]
    [InlineData("get", "/ai/usage/records")]
    [InlineData("post", "/ai/preference")]
    [InlineData("post", "/ai/attachment")]
    [InlineData("post", "/ai/chat")]
    [InlineData("post", "/ai/chat/stream")]
    [InlineData("delete", "/ai/session/{sessionId}")]
    [InlineData("get", "/ai/model/list")]
    [InlineData("get", "/ai/model/{id}")]
    [InlineData("post", "/ai/model")]
    [InlineData("put", "/ai/model")]
    [InlineData("put", "/ai/model/changeStatus")]
    [InlineData("put", "/ai/model/setDefault")]
    [InlineData("post", "/ai/model/test")]
    [InlineData("delete", "/ai/model/{ids}")]
    [InlineData("get", "/ai/auto-task/list")]
    [InlineData("get", "/ai/auto-task/options")]
    [InlineData("get", "/ai/auto-task/recipients")]
    [InlineData("post", "/ai/auto-task/preview")]
    [InlineData("post", "/ai/auto-task")]
    [InlineData("put", "/ai/auto-task/{jobId}")]
    [InlineData("post", "/ai/auto-task/{jobId}/pause")]
    [InlineData("post", "/ai/auto-task/{jobId}/resume")]
    [InlineData("post", "/ai/auto-task/{jobId}/trigger")]
    [InlineData("delete", "/ai/auto-task/{jobId}")]
    public async Task 调度中心与AI端点应存在于OpenAPI文档(string method, string path)
    {
        var document = await factory.GetOpenApiDocumentAsync();

        Assert.NotNull(document["paths"]?[path]?[method]);
    }

    [Fact]
    public async Task 旧AI前缀应已从路由面移除()
    {
        var document = await factory.GetOpenApiDocumentAsync();
        var paths = document["paths"]?.AsObject().Select(pair => pair.Key).ToList() ?? [];

        Assert.DoesNotContain(paths, path => path.StartsWith("/snail-ai", StringComparison.OrdinalIgnoreCase));
        // /ai 只应有一份（不做双轨过渡）
        Assert.Contains("/ai/chat", paths);
    }

    private static async Task<int> ReadCodeAsync(HttpResponseMessage response)
    {
        var raw = await response.Content.ReadAsStringAsync();
        using var document = JsonDocument.Parse(raw);
        Assert.True(document.RootElement.TryGetProperty("code", out var code), raw);
        return code.GetInt32();
    }
}
