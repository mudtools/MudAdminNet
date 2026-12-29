using System.Diagnostics.Metrics;
using System.Text.Json;

using Microsoft.Extensions.AI;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Application.AI.Ports;
using MudAdmin.AI;
using MudAdmin.AI.Chat.Turns;
using MudAdmin.AI.Middleware;
using MudAdmin.AI.Tools;
using MudAdmin.SharedKernel.Options;

using MudAdmin.AI.Tools.Sources;
namespace MudAdmin.UnitTests.AI.Middleware;

/// <summary>
/// 动态工具检索护栏（纯内存）：候选数未超阈值不启用；超阈值才挂载 search_tools；
/// 检索与挂载严格限定在授权后的候选快照内，元工具本身不需要授权键。
/// </summary>
public sealed class DynamicToolSearchMiddlewareTests
{
    private const string Query = "订单";

    [Fact]
    public async Task 候选数未超过阈值时不贡献检索工具()
    {
        var state = new AiDynamicToolSearchState(40, Candidates(2), []);
        var tools = await ContributeAsync(state);

        Assert.Empty(tools);
    }

    [Fact]
    public async Task 候选数超过阈值时贡献免授权检索工具()
    {
        var state = new AiDynamicToolSearchState(2, Candidates(3), []);
        var tools = await ContributeAsync(state);

        var tool = Assert.Single(tools);
        Assert.Equal("search_tools", tool.Descriptor.Name);
        Assert.False(tool.Descriptor.RequiresGrant);
        Assert.False(tool.Descriptor.WritesData);
    }

    [Fact]
    public async Task 命中工具写入挂载清单且二次命中不重复计数()
    {
        var mounted = new List<string>();
        var state = new AiDynamicToolSearchState(1, Candidates(2), mounted);
        var tools = await ContributeAsync(state);
        var function = Assert.Single(tools).Function;

        var first = AsText(await function.InvokeAsync(new AIFunctionArguments { ["query"] = Query }));
        using (var document = JsonDocument.Parse(first))
        {
            var hit = document.RootElement.GetProperty("tools").EnumerateArray().Single();
            Assert.Equal("订单查询", hit.GetProperty("name").GetString());
            Assert.Equal("biz:order-query", hit.GetProperty("tool_key").GetString());
        }

        Assert.Equal(["biz:order-query"], mounted);

        _ = await function.InvokeAsync(new AIFunctionArguments { ["query"] = Query });
        Assert.Single(mounted);
    }

    [Fact]
    public async Task 未命中返回可解析的空结果错误信封()
    {
        var state = new AiDynamicToolSearchState(1, Candidates(2), []);
        var tools = await ContributeAsync(state);
        var function = Assert.Single(tools).Function;

        var result = AsText(await function.InvokeAsync(new AIFunctionArguments { ["query"] = "不存在的关键词" }));

        using var document = JsonDocument.Parse(result);
        Assert.Equal("tool_search_empty", document.RootElement.GetProperty("error").GetString());
    }

    [Fact]
    public async Task 命中挂载会记录动态挂载指标()
    {
        var measurements = new List<(string Tool, long Value)>();
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, meter) =>
        {
            if (instrument.Meter.Name == AiToolMetrics.MeterName)
            {
                listener.EnableMeasurementEvents(instrument);
            }
        };
        listener.SetMeasurementEventCallback<long>((instrument, value, tags, _) =>
        {
            if (instrument.Name == "ai.tool.dynamic.mount")
            {
                foreach (var tag in tags)
                {
                    if (tag.Key == "tool")
                    {
                        measurements.Add((tag.Value?.ToString() ?? string.Empty, value));
                    }
                }
            }
        });
        listener.Start();

        var mounted = new List<string>();
        var state = new AiDynamicToolSearchState(1, Candidates(2), mounted);
        var tools = await ContributeAsync(state);
        var function = Assert.Single(tools).Function;
        _ = await function.InvokeAsync(new AIFunctionArguments { ["query"] = Query });

        var measurement = Assert.Single(measurements);
        Assert.Equal("biz:order-query", measurement.Tool);
        Assert.Equal(1, measurement.Value);
    }

    private static async Task<IReadOnlyList<AiToolFunction>> ContributeAsync(AiDynamicToolSearchState state)
    {
        var scope = new AiTurnAttemptScope
        {
            ToolScope = new AiTurnToolScope
            {
                UserId = 1,
                SessionId = "session-1",
                Proposals = new AiToolProposalState(),
                DocumentBudget = new AiDocumentTurnBudget(new AiDocumentToolOptions()),
                SkillResourceBudget = new AiSkillResourceTurnBudget(new AiSkillOptions()),
                SkillResourceCache = new Dictionary<string, (long Bytes, string Content)>(),
                Retrieval = new AiRetrievalLedger()
            },
            ToolBudget = new AiToolTurnBudget(new AiToolRuntimeOptions()),
            ToolTimeout = TimeSpan.FromSeconds(5),
            ToolHardCap = 1000,
            SubContext = null,
            SubAgentNames = new Dictionary<long, string>(),
            DynamicSearch = state,
            Retrieval = new AiRetrievalLedger()
        };

        return await new DynamicToolSearchMiddleware().ContributeToolsAsync(null!, scope, default);
    }

    /// <summary>只包含「已授权」的候选：未授权键不会出现在快照里，检索永远无法越权挂载。</summary>
    private static List<AiDynamicToolCandidate> Candidates(int count)
        => Enumerable.Range(0, count)
            .Select(index => new AiDynamicToolCandidate(
                new AiToolDescriptor(index == 0 ? "订单查询" : $"tool{index}",
                    index == 0 ? "订单查询" : $"工具{index}",
                    index == 0 ? "按订单号查询订单" : $"第{index}号工具",
                    "builtin", index == 0 ? "biz:order-query" : $"builtin:tool{index}",
                    RequiresGrant: false),
                AIFunctionFactory.Create(() => "ok", $"tool{index}")))
            .ToList();

    private static string AsText(object? result) => result switch
    {
        string text => text,
        JsonElement element when element.ValueKind == JsonValueKind.String => element.GetString() ?? string.Empty,
        JsonElement element => element.GetRawText(),
        _ => result?.ToString() ?? string.Empty
    };
}
