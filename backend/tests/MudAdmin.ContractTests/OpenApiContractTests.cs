using System.Text.Json.Nodes;

namespace MudAdmin.ContractTests;

/// <summary>
/// OpenAPI 契约门禁（对应 docs/需求说明-01-系统基础设施.md 与 backend/AGENTS.md「交付门槛」）：
/// 基线入库后，任何端点/参数/响应码/模型属性的缺失或类型变更都会让本测试变红；
/// 新增端点与新增属性允许（新增模块时持续扩充）。
/// 更新基线：设置环境变量 MUDADMIN_CONTRACT_UPDATE=1 后运行，审查 diff 再提交。
/// </summary>
public sealed class OpenApiContractTests(ApiHostFactory factory) : IClassFixture<ApiHostFactory>
{
    private const string BaselineFile = "openapi.baseline.json";

    private async Task<JsonNode> LoadDocumentAsync()
    {
        var client = factory.CreateClient();
        var json = await client.GetStringAsync("/openapi/v1.json");
        return JsonNode.Parse(json) ?? throw new InvalidOperationException("OpenAPI 文档为空");
    }

    [Fact]
    public async Task OpenAPI契约面应与基线一致_仅允许新增()
    {
        var surface = OpenApiSurface.Extract(await LoadDocumentAsync());

        if (OpenApiSurface.UpdateMode)
        {
            OpenApiSurface.WriteBaseline(BaselineFile, surface);
            return;
        }

        var baseline = OpenApiSurface.TryReadBaseline(BaselineFile);
        if (baseline is null)
        {
            OpenApiSurface.WriteBaseline(BaselineFile, surface);
            Assert.Fail($"基线缺失，已生成 Baselines/{BaselineFile}；请审查内容后提交，再执行门禁。");
        }

        var violations = OpenApiSurface.Diff(baseline!, surface);
        Assert.True(violations.Count == 0,
            "OpenAPI 契约出现回退（允许新增，禁止变更/缺失）：\n  " + string.Join("\n  ", violations));
    }

    /// <summary>
    /// 关键端点存在性：即使误把基线整体重生，也能拦住「模块未注册/路由被删」这类回归。
    /// 路径必须与源 plus-ui 契约一致（docs/需求说明-01-系统基础设施.md 路由 1:1）。
    /// </summary>
    [Theory]
    [InlineData("post", "/auth/login")]
    [InlineData("post", "/auth/logout")]
    [InlineData("post", "/auth/refresh")]
    [InlineData("get", "/auth/code")]
    [InlineData("get", "/system/user/getInfo")]
    [InlineData("get", "/system/menu/getRouters")]
    [InlineData("get", "/system/about")]
    [InlineData("get", "/monitor/online/list")]
    [InlineData("get", "/monitor/operlog/list")]
    [InlineData("get", "/monitor/loginInfo/list")]
    [InlineData("get", "/resource/message/box")]
    [InlineData("put", "/resource/message/read/{messageId}")]
    [InlineData("post", "/resource/message/read/batch")]
    [InlineData("get", "/resource/oss/list")]
    [InlineData("get", "/tool/gen/list")]
    [InlineData("post", "/workflow/task/startWorkFlow")]
    [InlineData("post", "/workflow/task/completeTask")]
    [InlineData("get", "/workflow/eventWait/list")]
    [InlineData("post", "/workflow/designer/save-json")]
    [InlineData("get", "/workflow/designer/query-def")]
    [InlineData("get", "/workflow/designer/query-def/{id}")]
    [InlineData("get", "/workflow/designer/query-flow-chart/{id}")]
    [InlineData("get", "/workflow/designer/handler-type")]
    [InlineData("get", "/workflow/designer/handler-result")]
    [InlineData("get", "/workflow/designer/handler-feedback")]
    [InlineData("get", "/workflow/designer/handler-dict")]
    [InlineData("get", "/workflow/designer/node-ext")]
    [InlineData("get", "/workflow/designer/listener-list")]
    [InlineData("get", "/workflow/designer/execute/load/{taskId}")]
    [InlineData("get", "/workflow/designer/execute/hisLoad/{hisTaskId}")]
    [InlineData("get", "/workflow/designer/execute/instance/{instanceId}")]
    [InlineData("post", "/workflow/designer/execute/handle")]
    public async Task 关键端点应存在于OpenAPI文档(string method, string path)
    {
        var document = await LoadDocumentAsync();
        var operation = document["paths"]?[path]?[method];
        Assert.NotNull(operation);
    }

    [Fact]
    public async Task AI工具授权契约应使用稳定ToolKey()
    {
        var document = await LoadDocumentAsync();
        var schemas = document["components"]?["schemas"] as JsonObject;
        var requestProperties = schemas?["AiToolGrantRequest"]?["properties"] as JsonObject;
        Assert.NotNull(requestProperties);
        Assert.NotNull(requestProperties["toolKey"]);
        Assert.Null(requestProperties["toolName"]);

        var itemProperties = schemas?["AiToolItem"]?["properties"] as JsonObject;
        Assert.NotNull(itemProperties);
        Assert.NotNull(itemProperties["toolKey"]);
        // 管理端列表同时需要调用名与产品名（工具标识 / 工具名称）
        Assert.NotNull(itemProperties["name"]);
        Assert.NotNull(itemProperties["displayName"]);
    }

    [Fact]
    public async Task 智能体契约不得暴露未实现字段且选项应携带交互快照()
    {
        var document = await LoadDocumentAsync();
        var schemas = document["components"]?["schemas"] as JsonObject;
        var basic = schemas?["AiAgentBasicConfig"]?["properties"] as JsonObject;
        var knowledge = schemas?["AiAgentKnowledgeConfig"]?["properties"] as JsonObject;
        var agentOption = schemas?["AiAgentOption"]?["properties"] as JsonObject;
        var runtime = schemas?["AiRuntimeInfo"]?["properties"] as JsonObject;

        Assert.NotNull(basic);
        Assert.NotNull(knowledge);
        Assert.NotNull(agentOption);
        Assert.NotNull(runtime);
        Assert.Null(basic["webSearch"]);
        Assert.NotNull(knowledge["rerankModelKey"]);
        Assert.Null(runtime["multiAgent"]);
        Assert.NotNull(agentOption["basic"]);
    }

    [Fact]
    public async Task 智能体列表契约不得暴露配置或凭据()
    {
        var document = await LoadDocumentAsync();
        var schemas = document["components"]?["schemas"] as JsonObject;
        var properties = schemas?["SysAiAgentVo"]?["properties"] as JsonObject;
        Assert.NotNull(properties);

        Assert.Null(properties["config"]);
        Assert.Null(properties["configJson"]);
        Assert.DoesNotContain(properties.Select(pair => pair.Key), name =>
            name.Contains("token", StringComparison.OrdinalIgnoreCase)
            || name.Contains("secret", StringComparison.OrdinalIgnoreCase)
            || name.Contains("header", StringComparison.OrdinalIgnoreCase)
            || name.Contains("apiKey", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task 消息盒子应暴露分页未读契约且已读请求不得接收用户身份()
    {
        var document = await LoadDocumentAsync();
        var boxOperation = document["paths"]?["/resource/message/box"]?["get"] as JsonObject;
        var parameters = boxOperation?["parameters"] as JsonArray;
        var parameterNames = parameters?
            .Select(parameter => parameter?["name"]?.GetValue<string>())
            .Where(name => name is not null)
            .ToArray();

        Assert.NotNull(parameterNames);
        Assert.Contains("category", parameterNames);
        Assert.Contains("pageNum", parameterNames);
        Assert.Contains("pageSize", parameterNames);
        Assert.DoesNotContain("userId", parameterNames);

        var schemas = document["components"]?["schemas"] as JsonObject;
        var boxProperties = schemas?["SysMessageBoxVo"]?["properties"];
        Assert.NotNull(boxProperties?["list"]);
        Assert.NotNull(boxProperties?["hasMore"]);
        Assert.NotNull(boxProperties?["unreadCount"]);

        var messageProperties = schemas?["SysMessageVo"]?["properties"];
        Assert.NotNull(messageProperties?["isRead"]);
        Assert.NotNull(messageProperties?["readAt"]);

        var batchProperties = schemas?["SysMessageReadBatchBo"]?["properties"];
        Assert.NotNull(batchProperties?["messageIds"]);
        Assert.Null(batchProperties?["userId"]);
    }

    [Theory]
    [InlineData("/warm-flow/save-json")]
    [InlineData("/warm-flow/query-def")]
    [InlineData("/warm-flow/execute/handle")]
    [InlineData("/warm-flow-ui/config")]
    [InlineData("/workflow/designer-ui/config")]
    public async Task 旧设计器路由与已删除配置端点不应存在(string path)
    {
        var document = await LoadDocumentAsync();
        Assert.Null(document["paths"]?[path]);
    }

    [Fact]
    public async Task 已删除设计器配置模型不应存在()
    {
        var document = await LoadDocumentAsync();
        var schemas = document["components"]?["schemas"] as JsonObject;

        Assert.Null(schemas?["WarmFlowConfigVo"]);
        Assert.Null(schemas?["ROfWarmFlowConfigVo"]);
    }

    /// <summary>
    /// 角色授权接口已按域拆分（docs/需求说明-02-组织机构权限架构.md）：旧的混合端点必须消失，
    /// 两个新端点必须存在，避免回退成"菜单+数据权限一次提交"。
    /// </summary>
    [Fact]
    public async Task 角色授权接口应为按域拆分的两个端点()
    {
        var document = await LoadDocumentAsync();
        var paths = document["paths"] as JsonObject;

        Assert.Null(paths?["/system/role/permission"]);
        Assert.NotNull(paths?["/system/role/menus"]);
        Assert.NotNull(paths?["/system/role/data-scope"]);
    }
}
