using System.Reflection;
using System.Text.Json;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Api.Contracts.Push;
using MudAdmin.Domain.AI;
using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.UnitTests.AI.Automation;

/// <summary>
/// 运行记录 / 投递契约夹具（docs/contracts/ai-agent-run-records.json）：
/// 夹具是前后端唯一字段与枚举来源——后端常量、DTO 序列化属性名必须与夹具一致，
/// 否则前端列表/详情会拿到 undefined 字段（静默降级为空白）。
/// </summary>
public sealed class AiAgentRunContractFixtureTests
{
    private static readonly JsonDocument Fixture = LoadFixture();

    private static readonly string[] ExpectedIdentities = ["creator", "system"];

    [Fact]
    public void 状态与身份常量应与夹具一致()
    {
        var statuses = typeof(SysAiAgentRun)
            .GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(field => field.Name.StartsWith("Status", StringComparison.Ordinal)
                         && field.FieldType == typeof(string))
            .Select(field => (string)field.GetValue(null)!)
            .OrderBy(value => value, StringComparer.Ordinal)
            .ToList();

        Assert.Equal(FixtureStatuses("statuses").OrderBy(value => value, StringComparer.Ordinal), statuses);
        Assert.Equal(ExpectedIdentities,
            new[] { SysAiAgentRun.IdentityCreator, SysAiAgentRun.IdentitySystem });
    }

    [Fact]
    public void 终态集合应与夹具一致()
    {
        var terminal = JsonSerializer.SerializeToElement(SysAiAgentRun.TerminalStatuses, JsonDefaults.Web)
            .EnumerateArray().Select(value => value.GetString()).OrderBy(value => value, StringComparer.Ordinal);

        var expected = FixtureStatuses("terminalStatuses").OrderBy(value => value, StringComparer.Ordinal);
        Assert.Equal(expected, terminal);
    }

    [Fact]
    public void 投递状态常量应与夹具一致()
    {
        var actual = typeof(SysAiAgentRun)
            .GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(field => field.Name.StartsWith("Delivery", StringComparison.Ordinal))
            .Select(field => (string)field.GetValue(null)!)
            .OrderBy(value => value, StringComparer.Ordinal)
            .ToList();

        var expected = FixtureStatuses("deliveryStatuses").OrderBy(value => value, StringComparer.Ordinal);
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void 错误码常量应与夹具完全一致()
    {
        var actual = typeof(AiAgentRunErrorCodes)
            .GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(field => field.FieldType == typeof(string))
            .Select(field => (string)field.GetValue(null)!)
            .OrderBy(value => value, StringComparer.Ordinal)
            .ToList();

        var expected = FixtureStatuses("errorCodes").OrderBy(value => value, StringComparer.Ordinal);
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void 列表项序列化字段应与夹具一致()
    {
        var item = new AiAgentRunListItem(1L, "42:20261216093000", 42L, "每日巡检", "Succeeded",
            "creator", 7L, 1, 2, 10, 15, 500, null, null, null, "Delivered", DateTime.UtcNow);
        Assert.Equal(FixtureStatuses("listItemFields"), PropertyNames(item));
    }

    [Fact]
    public void 详情序列化字段应为列表项加补齐字段()
    {
        var details = new AiAgentRunDetails(1L, "42:20261216093000", 42L, "每日巡检", "Failed",
            "creator", 7L, 7L, "42:20261216093000", 7L, 70L, 1, 2, 10, 15, 500,
            "model_unavailable", "模型调用失败", null, null, null, "Failed", DateTime.UtcNow);

        // 详情 = 列表项全集 + 补齐字段；声明顺序由记录定义决定，这里按集合同口径校验
        var expected = FixtureStatuses("listItemFields")
            .Concat(FixtureStatuses("detailsAdditionalFields"))
            .ToHashSet(StringComparer.Ordinal);
        var actual = PropertyNames(details);
        Assert.Equal(expected.Count, actual.Count);
        Assert.All(actual, name => Assert.Contains(name, expected));
    }

    [Fact]
    public void 工具调用轨迹字段应与夹具一致()
    {
        var trace = new AiToolCallTrace("查询订单", "命中 3 条", 120);
        Assert.Equal(FixtureStatuses("toolCallFields"), PropertyNames(trace));
    }

    [Fact]
    public void 提案项字段应与夹具一致()
    {
        var proposal = new AiAgentRunProposalItem(9L, "createOrder", "Approved",
            DateTime.UtcNow, DateTime.UtcNow);
        Assert.Equal(FixtureStatuses("proposalFields"), PropertyNames(proposal));
    }

    [Fact]
    public void 运行轨迹字段应与夹具一致()
    {
        var trail = new AiAgentRunTrailResult(1L, "42:20261216093000", 42L, "每日巡检", "Succeeded",
            7L, 7L, "42:20261216093000", 7L, 70L, 2, 10, 500, 0,
            [], 0, [], [], []);
        Assert.Equal(FixtureStatuses("trailFields"), PropertyNames(trail));
    }

    [Fact]
    public void 筛选条件序列化字段应与夹具一致()
    {
        var filter = new AiAgentRunListFilter(42L, "Running", 7L, null, null, 1, 20);
        Assert.Equal(FixtureStatuses("filterFields"), PropertyNames(filter));
    }

    [Fact]
    public void 聊天请求应忽略客户端传入的自动运行上下文()
    {
        const string json = """{"messages":[{"role":"user","content":"你好"}],"autoRun":{"runKey":"x","maxTurns":50}}""";
        var request = JsonSerializer.Deserialize<AiChatRequest>(json, JsonDefaults.Web)!;

        Assert.Null(request.AutoRun);
        Assert.DoesNotContain("\"autoRun\"", JsonSerializer.Serialize(request, JsonDefaults.Web),
            StringComparison.Ordinal);
    }

    [Fact]
    public void 投递消息体序列化字段应与夹具一致()
    {
        var payload = PushPayload.Of(PushType.Message, PushSource.Backend, "AI 自动任务完成", null, "/ai-ops/run-records?id=1");
        Assert.Equal(FixtureStatuses("deliveryPayloadFields"), PropertyNames(payload));
    }

    private static List<string> FixtureStatuses(string property)
        => Fixture.RootElement.GetProperty(property).EnumerateArray()
            .Select(value => value.GetString()!)
            .ToList();

    private static List<string> PropertyNames(object value)
        // 用 Storage（保留 null）拿「声明字段全集」：Web 会忽略 null，不能代表契约面
        => JsonSerializer.SerializeToElement(value, JsonDefaults.Storage).EnumerateObject()
            .Select(property => property.Name)
            .ToList();

    private static JsonDocument LoadFixture()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            var candidate = Path.Combine(directory.FullName, "docs", "contracts", "ai-agent-run-records.json");
            if (File.Exists(candidate))
            {
                return JsonDocument.Parse(File.ReadAllText(candidate));
            }
            directory = directory.Parent;
        }
        throw new FileNotFoundException("未找到 docs/contracts/ai-agent-run-records.json");
    }
}
