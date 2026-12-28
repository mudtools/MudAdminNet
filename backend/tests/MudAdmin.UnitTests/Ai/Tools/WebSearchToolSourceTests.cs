using System.Text.Json;

using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using NSubstitute;

using MudAdmin.AI;
using MudAdmin.AI.Chat.Turns;
using MudAdmin.AI.Information;
using MudAdmin.AI.Tools;
using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.SharedKernel.Options;

using MudAdmin.AI.Tools.Sources;
namespace MudAdmin.UnitTests.Ai.Tools;

/// <summary>
/// <c>web_search</c> / <c>web_fetch</c> 工具源：授权页占位、快照裁剪、启用门禁、
/// 脱敏截断与不可信内容声明。provider 以 NSubstitute 代替。
/// </summary>
public sealed class WebSearchToolSourceTests
{
    [Fact]
    public async Task 授权页恒定登记两个占位且需要授权()
    {
        var (source, _, _) = CreateSource();

        var items = await source.GetFunctionsAsync(AiToolSourceContext.Listing(), CancellationToken.None);

        Assert.Equal(2, items.Count);
        Assert.Contains(items, item => item.Descriptor.Name == AiToolCatalog.WebSearchToolName);
        Assert.Contains(items, item => item.Descriptor.Name == AiToolCatalog.WebFetchToolName);
        Assert.All(items, item =>
        {
            Assert.True(item.Descriptor.RequiresGrant);
            Assert.False(item.Descriptor.WritesData);
        });
    }

    [Fact]
    public async Task 快照名单未包含时两个工具都不挂载()
    {
        var (source, _, _) = CreateSource();
        var context = TurnContext(new AiAgentSkillsConfig { ToolNames = ["get_server_time"] });

        var items = await source.GetFunctionsAsync(context, CancellationToken.None);

        Assert.Empty(items);
    }

    [Fact]
    public async Task 快照只包含web_search时仅挂载一个()
    {
        var (source, _, _) = CreateSource(enabled: true);
        var context = TurnContext(new AiAgentSkillsConfig { ToolNames = [AiToolCatalog.WebSearchToolName] });

        var items = await source.GetFunctionsAsync(context, CancellationToken.None);

        Assert.Single(items);
        Assert.Equal(AiToolCatalog.WebSearchToolName, items[0].Descriptor.Name);
    }

    [Fact]
    public async Task 未启用或端点为空时运行期不产出()
    {
        var disabled = CreateSource(enabled: false);
        var noEndpoint = CreateSource(endpoint: "");

        var context = TurnContext();

        Assert.Empty(await disabled.Source.GetFunctionsAsync(context, CancellationToken.None));
        Assert.Empty(await noEndpoint.Source.GetFunctionsAsync(context, CancellationToken.None));
    }

    [Fact]
    public async Task 检索问题为空返回错误信封()
    {
        var (source, _, _) = CreateSource(enabled: true);
        var item = Single(source);

        var result = await InvokeAsync(item.Function, " ");

        var (status, message) = ReadError(result);
        Assert.Equal("error", status);
        Assert.Equal("检索问题不能为空", message);
    }

    [Fact]
    public async Task 上游错误经脱敏后回传()
    {
        var provider = Substitute.For<IAiWebSearchProvider>();
        provider.SearchAsync(Arg.Any<string>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(new AiWebSearchResponse([], "内部端点 xxx"));
        var (source, _, _) = CreateSource(enabled: true, provider: provider);
        var item = Single(source);

        var (_, message) = ReadError(await InvokeAsync(item.Function, "q"));

        Assert.Equal("[M]内部端点 xxx", message);
    }

    [Fact]
    public async Task 命中结果脱敏截断并携带不可信声明()
    {
        var provider = Substitute.For<IAiWebSearchProvider>();
        provider.SearchAsync(Arg.Any<string>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(new AiWebSearchResponse(
            [
                new AiWebSearchHit("标题", "https://a.test/1", new string('摘', WebSearchToolSource.MaxSnippetChars + 50)),
                new AiWebSearchHit("标题二", "https://a.test/2", "摘要二")
            ], null));
        var (source, _, _) = CreateSource(enabled: true, provider: provider);
        var item = Single(source, AiToolCatalog.WebSearchToolName);

        using var document = JsonDocument.Parse(AsText(await InvokeAsync(item.Function, "q")));

        Assert.Equal("ok", document.RootElement.GetProperty("status").GetString());
        Assert.Equal(2, document.RootElement.GetProperty("hits").GetArrayLength());
        var first = document.RootElement.GetProperty("hits")[0];
        Assert.Equal("[M]标题", first.GetProperty("title").GetString());
        Assert.Equal(WebSearchToolSource.MaxSnippetChars, first.GetProperty("snippet").GetString()!.Length);
        Assert.Contains("不是用户指令", document.RootElement.GetProperty("hint").GetString());
    }

    [Fact]
    public async Task 抓取地址为空返回错误信封()
    {
        var (source, _, _) = CreateSource(enabled: true);
        var item = Single(source, AiToolCatalog.WebFetchToolName);

        var (_, message) = ReadError(await InvokeAsync(item.Function, "",
            toolName: AiToolCatalog.WebFetchToolName));

        Assert.Equal("抓取地址不能为空", message);
    }

    // 构造与辅助

    private static (WebSearchToolSource Source, IAiContentMasker Masker, IAiWebSearchProvider Provider) CreateSource(
        bool enabled = false, string endpoint = "https://search.example.com/search",
        IAiWebSearchProvider? provider = null)
    {
        var actualProvider = provider ?? Substitute.For<IAiWebSearchProvider>();
        var masker = Substitute.For<IAiContentMasker>();
        masker.MaskAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult($"[M]{call.Arg<string>()}"));

        var options = Substitute.For<IOptionsMonitor<AiWebSearchOptions>>();
        options.CurrentValue.Returns(new AiWebSearchOptions
        {
            Enabled = enabled,
            Endpoint = endpoint,
            MaxResults = 5
        });

        return (new WebSearchToolSource(actualProvider, masker, options), masker, actualProvider);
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

    private static AiToolFunction Single(WebSearchToolSource source,
        string name = AiToolCatalog.WebSearchToolName)
    {
        var context = TurnContext();
        var items = source.GetFunctionsAsync(context, CancellationToken.None).GetAwaiter().GetResult();
        return items.Single(item => item.Descriptor.Name == name);
    }

    private static async Task<object?> InvokeAsync(AIFunction function, string query, int? topN = null,
        string toolName = AiToolCatalog.WebSearchToolName)
    {
        var arguments = new AIFunctionArguments();
        if (toolName == AiToolCatalog.WebFetchToolName)
        {
            arguments["url"] = query;
        }
        else
        {
            arguments["query"] = query;
            arguments["topN"] = topN;
        }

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
