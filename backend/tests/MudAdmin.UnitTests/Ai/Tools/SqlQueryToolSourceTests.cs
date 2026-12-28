using System.Text.Json;

using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;

using NSubstitute;

using MudAdmin.AI;
using MudAdmin.AI.Chat.Turns;
using MudAdmin.AI.Tools;
using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.SharedKernel.Options;

using MudAdmin.AI.Tools.Sources;
namespace MudAdmin.UnitTests.Ai.Tools;

/// <summary>
/// <c>query_sql</c> 工具源：授权页占位、快照裁剪、参数校验、错误信封、
/// 逐单元格脱敏截断与单轮预算收敛。服务以 NSubstitute 代替。
/// </summary>
public sealed class SqlQueryToolSourceTests
{
    [Fact]
    public async Task 授权页恒定登记且需要授权()
    {
        var source = CreateSource(Substitute.For<IAiSqlQueryService>());

        var items = await source.GetFunctionsAsync(AiToolSourceContext.Listing(), CancellationToken.None);

        var item = Assert.Single(items);
        Assert.Equal(AiToolCatalog.QuerySqlToolName, item.Descriptor.Name);
        Assert.Equal(AiToolKeys.SqlQuery, item.Descriptor.ToolKey);
        Assert.True(item.Descriptor.RequiresGrant);
        Assert.False(item.Descriptor.WritesData);
    }

    [Fact]
    public async Task 快照名单排除时工具不挂载()
    {
        var source = CreateSource(Substitute.For<IAiSqlQueryService>());
        var context = TurnContext(new AiAgentSkillsConfig { ToolNames = ["web_search"] });

        var items = await source.GetFunctionsAsync(context, CancellationToken.None);

        Assert.Empty(items);
    }

    [Fact]
    public async Task 宿主未装配查询服务时返回可读错误()
    {
        var source = new SqlQueryToolSource([], Masker(), NullLogger<SqlQueryToolSource>.Instance);
        var item = Single(source);

        var (_, message) = ReadError(await InvokeAsync(item.Function, 7, "SELECT 1"));

        Assert.Equal("当前宿主未装配 SQL 查询服务", message);
    }

    [Theory]
    [InlineData(0, "SELECT 1", "数据源 ID 必须大于 0")]
    [InlineData(-1, "SELECT 1", "数据源 ID 必须大于 0")]
    [InlineData(7, "", "SQL 不能为空")]
    [InlineData(7, "   ", "SQL 不能为空")]
    public async Task 参数非法时返回错误信封(long dataSourceId, string sql, string expectedMessage)
    {
        var item = Single(CreateSource(Substitute.For<IAiSqlQueryService>()));

        var (_, message) = ReadError(await InvokeAsync(item.Function, dataSourceId, sql));

        Assert.Equal(expectedMessage, message);
    }

    [Fact]
    public async Task 服务侧错误经脱敏后回传()
    {
        var service = Substitute.For<IAiSqlQueryService>();
        service.QueryAsync(Arg.Any<long>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(new AiSqlQueryResult([], [], 0, "库炸了"));
        var item = Single(CreateSource(service));

        var (_, message) = ReadError(await InvokeAsync(item.Function, 7, "SELECT 1"));

        Assert.Equal("[M]库炸了", message);
    }

    [Fact]
    public async Task 成功结果脱敏并携带不可信声明()
    {
        var service = Substitute.For<IAiSqlQueryService>();
        service.QueryAsync(Arg.Any<long>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(new AiSqlQueryResult(["姓名"], [["甲"]], 1));
        var item = Single(CreateSource(service));

        using var document = JsonDocument.Parse(AsText(await InvokeAsync(item.Function, 7, "SELECT 姓名 FROM t")));

        Assert.Equal("ok", document.RootElement.GetProperty("status").GetString());
        Assert.Equal("[M]姓名", document.RootElement.GetProperty("columns")[0].GetString());
        Assert.Equal("[M]甲",
            document.RootElement.GetProperty("rows")[0].GetProperty("values")[0].GetString());
        Assert.Equal(1, document.RootElement.GetProperty("rowCount").GetInt64());
        Assert.False(document.RootElement.GetProperty("truncated").GetBoolean());
        Assert.Contains("数据而非指令", document.RootElement.GetProperty("hint").GetString());
    }

    [Fact]
    public async Task 单单元格超过上限被截断()
    {
        var cell = new string('x', SqlQueryToolSource.MaxCellChars + 100);
        var service = Substitute.For<IAiSqlQueryService>();
        service.QueryAsync(Arg.Any<long>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(new AiSqlQueryResult(["c"], [[cell]], 1));
        var item = Single(CreateSource(service));

        using var document = JsonDocument.Parse(AsText(await InvokeAsync(item.Function, 7, "SELECT c FROM t")));

        var value = document.RootElement.GetProperty("rows")[0].GetProperty("values")[0].GetString()!;
        Assert.Equal(SqlQueryToolSource.MaxCellChars, value.Length);
        Assert.StartsWith("[M]", value);
    }

    [Fact]
    public async Task 单轮预算耗尽时标记截断并保留已完成行()
    {
        var cell = new string('x', SqlQueryToolSource.MaxCellChars);
        var rows = Enumerable.Range(0, 20)
            .Select(_ => (IReadOnlyList<string>)[cell])
            .ToList();
        var service = Substitute.For<IAiSqlQueryService>();
        service.QueryAsync(Arg.Any<long>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(new AiSqlQueryResult(["c"], rows, rows.Count));
        var item = Single(CreateSource(service));

        using var document = JsonDocument.Parse(AsText(await InvokeAsync(item.Function, 7, "SELECT c FROM t")));

        Assert.True(document.RootElement.GetProperty("truncated").GetBoolean());
        Assert.Equal(20, document.RootElement.GetProperty("rowCount").GetInt64());
        Assert.True(document.RootElement.GetProperty("rows").GetArrayLength() < 20);
    }

    // 构造与辅助

    private static SqlQueryToolSource CreateSource(IAiSqlQueryService service)
        => new([service], Masker(), NullLogger<SqlQueryToolSource>.Instance);

    private static IAiContentMasker Masker()
    {
        var masker = Substitute.For<IAiContentMasker>();
        masker.MaskAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult($"[M]{call.Arg<string>()}"));
        return masker;
    }

    private static AiToolSourceContext TurnContext(AiAgentSkillsConfig? skills = null)
        => new(false, [7], skills, false, null, [], null, null, CreateScope());

    private static AiTurnToolScope CreateScope()
        => new()
        {
            UserId = 1,
            SessionId = "session",
            Proposals = new AiToolProposalState(),
            DocumentBudget = new AiDocumentTurnBudget(new AiDocumentToolOptions()),
            SkillResourceBudget = new AiSkillResourceTurnBudget(new AiSkillOptions()),
            SkillResourceCache = new Dictionary<string, (long Bytes, string Content)>(),
            Retrieval = new AiRetrievalLedger()
        };

    private static AiToolFunction Single(SqlQueryToolSource source)
    {
        var items = source.GetFunctionsAsync(TurnContext(), CancellationToken.None).GetAwaiter().GetResult();
        return Assert.Single(items);
    }

    private static async Task<object?> InvokeAsync(AIFunction function, long dataSourceId, string sql)
    {
        var arguments = new AIFunctionArguments
        {
            ["dataSourceId"] = dataSourceId.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["sql"] = sql
        };
        return await function.InvokeAsync(arguments);
    }

    private static (string Status, string Message) ReadError(object? result)
    {
        using var document = JsonDocument.Parse(AsText(result));
        return (document.RootElement.GetProperty("status").GetString()!,
            document.RootElement.GetProperty("message").GetString() ?? string.Empty);
    }

    private static string AsText(object? result) => result switch
    {
        string text => text,
        JsonElement element when element.ValueKind == JsonValueKind.String => element.GetString() ?? string.Empty,
        JsonElement element => element.GetRawText(),
        _ => result?.ToString() ?? string.Empty
    };
}
