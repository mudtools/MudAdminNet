using System.Text.Json;

using Microsoft.Extensions.AI;
using Microsoft.Extensions.Time.Testing;

using MudAdmin.AI;
using MudAdmin.AI.Chat.Turns;
using MudAdmin.AI.Middleware;
using MudAdmin.AI.Tools;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.UnitTests.Ai.Tools;

/// <summary>
/// 工具运行时护栏（中间件化后）：单轮预算、超时、错误信封、结果硬上限与文档读取预算；
/// 全部为纯内存用例，不触达模型与数据库。护栏行为由 ToolGuard/Reduction 中间件保证。
/// </summary>
public sealed class AiToolGuardTests
{
    private static AIFunctionArguments Arguments(string value)
        => new(new Dictionary<string, object?> { ["value"] = value });

    /// <summary>MAF 会把字符串结果规范化成 JSON 元素，这里统一取回文本。</summary>
    private static string AsText(object? result) => result switch
    {
        string text => text,
        JsonElement element when element.ValueKind == JsonValueKind.String => element.GetString() ?? string.Empty,
        JsonElement element => element.GetRawText(),
        _ => result?.ToString() ?? string.Empty
    };

    private const string DescriptorKey = "builtin:echo";

    private static readonly AiToolDescriptor Descriptor = new("echo", "回显", "回显入参",
        "builtin", DescriptorKey, RequiresGrant: false);

    private static AiMiddlewareAIFunction CreateGuarded(AIFunction inner, TimeSpan timeout, int hardCap,
        AiToolTurnBudget budget)
    {
        var toolScope = new AiTurnToolScope
        {
            UserId = 1,
            SessionId = "session-1",
            Proposals = new AiToolProposalState(),
            DocumentBudget = new AiDocumentTurnBudget(new AiDocumentToolOptions()),
            SkillResourceBudget = new AiSkillResourceTurnBudget(new AiSkillOptions()),
            SkillResourceCache = new Dictionary<string, (long Bytes, string Content)>(StringComparer.Ordinal),
            Retrieval = new AiRetrievalLedger(new FakeTimeProvider())
        };
        var attemptScope = new MudAdmin.AI.Chat.Turns.AiTurnAttemptScope
        {
            ToolScope = toolScope,
            ToolBudget = budget,
            ToolTimeout = timeout,
            ToolHardCap = hardCap,
            AutoRun = null,
            DynamicSearch = null,
            SubContext = null,
            SubAgentNames = new Dictionary<long, string>(),
            Retrieval = toolScope.Retrieval
        };
        var pipeline = new AiMiddlewarePipeline(
            [new TelemetryMiddleware(), new ToolGuardMiddleware(), new ReductionMiddleware()],
            []);
        var invoker = pipeline.BuildToolInvoker(attemptScope);
        return new AiMiddlewareAIFunction(Descriptor, inner, invoker);
    }

    [Fact]
    public async Task 结果超过硬上限时返回可解析的截断信封()
    {
        var tool = CreateGuarded(
            AIFunctionFactory.Create((string value) => value, "echo", "回显"),
            TimeSpan.FromSeconds(5), 100, new AiToolTurnBudget(new AiToolRuntimeOptions()));

        var result = await tool.InvokeAsync(Arguments(new string('x', 500)));

        using var document = JsonDocument.Parse(AsText(result));
        Assert.Equal("tool_result_truncated", document.RootElement.GetProperty("error").GetString());
        Assert.Equal(500, document.RootElement.GetProperty("chars").GetInt32());
        Assert.Equal(100, document.RootElement.GetProperty("content").GetString()!.Length);
    }

    [Fact]
    public async Task 未超上限时原样返回()
    {
        var tool = CreateGuarded(
            AIFunctionFactory.Create((string value) => value, "echo", "回显"),
            TimeSpan.FromSeconds(5), 100, new AiToolTurnBudget(new AiToolRuntimeOptions()));

        Assert.Equal("hello", AsText(await tool.InvokeAsync(Arguments("hello"))));
    }

    [Fact]
    public async Task 单轮调用次数耗尽后返回预算错误()
    {
        var budget = new AiToolTurnBudget(new AiToolRuntimeOptions { MaxCallsPerTurn = 1 });
        var tool = CreateGuarded(
            AIFunctionFactory.Create((string value) => value, "echo", "回显"),
            TimeSpan.FromSeconds(5), 1000, budget);

        Assert.Equal("first", AsText(await tool.InvokeAsync(Arguments("first"))));
        var second = await tool.InvokeAsync(Arguments("second"));

        using var document = JsonDocument.Parse(AsText(second));
        Assert.Equal("tool_budget_exhausted", document.RootElement.GetProperty("error").GetString());
        Assert.Equal(1, budget.Calls);
    }

    [Fact]
    public async Task 工具超时返回超时信封而不是抛出()
    {
        var tool = CreateGuarded(
            AIFunctionFactory.Create(async (CancellationToken ct) =>
            {
                await Task.Delay(TimeSpan.FromSeconds(5), ct);
                return "done";
            }, "slow", "故意变慢"),
            TimeSpan.FromMilliseconds(100), 1000, new AiToolTurnBudget(new AiToolRuntimeOptions()));

        var result = await tool.InvokeAsync(new AIFunctionArguments());

        using var document = JsonDocument.Parse(AsText(result));
        Assert.Equal("tool_timeout", document.RootElement.GetProperty("error").GetString());
    }

    [Fact]
    public async Task 工具异常转为可读错误信封()
    {
        var tool = CreateGuarded(
            AIFunctionFactory.Create(new Func<string, string>(value =>
                    throw new InvalidOperationException($"坏了:{value}")),
                "boom", "抛错"),
            TimeSpan.FromSeconds(5), 1000, new AiToolTurnBudget(new AiToolRuntimeOptions()));

        var result = await tool.InvokeAsync(Arguments("x"));

        using var document = JsonDocument.Parse(AsText(result));
        Assert.Equal("tool_failed", document.RootElement.GetProperty("error").GetString());
        Assert.Contains("坏了", document.RootElement.GetProperty("message").GetString());
    }

    [Fact]
    public async Task 单轮总结果字符耗尽后返回预算错误()
    {
        var budget = new AiToolTurnBudget(new AiToolRuntimeOptions { MaxTotalResultChars = 10 });
        var tool = CreateGuarded(
            AIFunctionFactory.Create((string value) => value, "echo", "回显"),
            TimeSpan.FromSeconds(5), 1000, budget);

        // 首条结果按剩余预算截断（10 字符），随后预算归零
        var first = await tool.InvokeAsync(Arguments(new string('x', 50)));
        using (var document = JsonDocument.Parse(AsText(first)))
        {
            Assert.Equal("tool_result_truncated", document.RootElement.GetProperty("error").GetString());
            Assert.Equal(10, document.RootElement.GetProperty("content").GetString()!.Length);
        }
        Assert.Equal(0, budget.RemainingChars);

        var second = await tool.InvokeAsync(Arguments("second"));
        using var secondDocument = JsonDocument.Parse(AsText(second));
        Assert.Equal("tool_budget_exhausted", secondDocument.RootElement.GetProperty("error").GetString());
        Assert.Contains("字符预算", secondDocument.RootElement.GetProperty("message").GetString());
    }

    [Fact]
    public void 文档预算分别约束读取次数与字符总量()
    {
        var budget = new AiDocumentTurnBudget(new AiDocumentToolOptions
        {
            MaxReadsPerTurn = 1,
            MaxReadCharsPerTurn = 100
        });

        Assert.True(budget.TryBeginRead(out _));
        Assert.False(budget.TryBeginRead(out var error));
        Assert.Contains("读取次数", error);

        budget.CompleteRead(80);
        Assert.Equal(20, budget.RemainingChars);
    }

    /// <summary>含技能注入边界的结果被硬上限截断时，必须保留完整结束边界且信封仍是合法 JSON。</summary>
    [Fact]
    public async Task 超长技能结果被截断时仍保留完整结束边界()
    {
        const string nonce = "ABCDEFGHIJKL";
        var startMarker = AiSkillToolBuilder.BuildStartMarker(nonce);
        var endMarker = AiSkillToolBuilder.BuildEndMarker(nonce);
        var skillContent = string.Concat(startMarker, Environment.NewLine, new string('字', 500),
            Environment.NewLine, endMarker, Environment.NewLine);

        var tool = CreateGuarded(
            AIFunctionFactory.Create((string value) => value, "skill_demo", "技能"),
            TimeSpan.FromSeconds(5), 100, new AiToolTurnBudget(new AiToolRuntimeOptions()));

        var result = await tool.InvokeAsync(Arguments(skillContent));

        using var document = JsonDocument.Parse(AsText(result));
        Assert.Equal("tool_result_truncated", document.RootElement.GetProperty("error").GetString());
        var content = document.RootElement.GetProperty("content").GetString()!;
        // 头部保留（起始边界仍在）、尾部结束边界完整、中间以省略号标注截断
        Assert.StartsWith(startMarker, content, StringComparison.Ordinal);
        Assert.EndsWith(endMarker, content, StringComparison.Ordinal);
        Assert.Contains("…", content, StringComparison.Ordinal);
        // 结束边界可取回且起止 nonce 一致
        Assert.True(AiSkillToolBuilder.TryReadBoundaries(content, out var readEnd));
        Assert.Equal(endMarker, readEnd);
    }
}
