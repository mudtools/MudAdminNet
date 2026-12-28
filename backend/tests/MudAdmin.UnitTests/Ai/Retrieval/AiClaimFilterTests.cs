using System.Runtime.CompilerServices;

using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using MudAdmin.AI;
using MudAdmin.AI.Retrieval;
using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.SharedKernel.Options;

using NSubstitute;

using MudAdmin.AI.Models;
namespace MudAdmin.UnitTests.Ai.Retrieval;

/// <summary>
/// Claim Filter 测试：门控、逐句改写、阈值回落与删除护栏、失败降级。
/// </summary>
public sealed class AiClaimFilterTests
{
    private static readonly AiModelDescriptor Model = new(
        1, "chat", "对话模型", "openai", "https://example.invalid/v1", "gpt-4o", "sk-test",
        30, 20, null, true, true);

    [Fact]
    public async Task 总开关关闭时不应调用模型()
    {
        var chat = new ScriptedChatClient(Json(new[] { (0, 0.1), (1, 0.1) }));
        var filter = Create(chat, new AiRagOptions { ClaimFilterEnabled = false }, enabledScope: true);

        var result = await filter.FilterAsync(Request("甲公司从事软件开发。乙公司主营餐饮业务。"));

        Assert.Equal("disabled", result.Reason);
        Assert.Equal("甲公司从事软件开发。乙公司主营餐饮业务。", result.Answer);
        Assert.Equal(0, chat.CallCount);
    }

    [Fact]
    public async Task 库级未启用时不应调用模型()
    {
        var chat = new ScriptedChatClient(Json(new[] { (0, 0.1), (1, 0.1) }));
        var filter = Create(chat, new AiRagOptions { ClaimFilterEnabled = true }, enabledScope: false);

        var result = await filter.FilterAsync(Request("甲公司从事软件开发。乙公司主营餐饮业务。"));

        Assert.Equal("scope_disabled", result.Reason);
        Assert.Equal(0, chat.CallCount);
    }

    [Fact]
    public async Task 低相关句应改写为无法确认()
    {
        var chat = new ScriptedChatClient(Json(new[] { (0, 0.9), (1, 0.1) }));
        var filter = Create(chat, new AiRagOptions
        {
            ClaimFilterEnabled = true,
            ClaimFilterMode = AiRagOptions.ClaimFilterModeStrict,
            ClaimMaxRemovalRatio = 0.6
        }, enabledScope: true);

        var result = await filter.FilterAsync(Request("甲公司从事软件开发。乙公司主营餐饮业务。"));

        Assert.Equal("甲公司从事软件开发。根据资料无法确认", result.Answer);
        Assert.Equal(1, result.RemovedSentences);
        Assert.Equal(2, result.TotalSentences);
        Assert.False(result.Degraded);
    }

    [Fact]
    public async Task 删除比例超限应收敛阈值而不是大面积误删()
    {
        var chat = new ScriptedChatClient(Json(new[] { (0, 0.9), (1, 0.45) }));
        var filter = Create(chat,
            new AiRagOptions
            {
                ClaimFilterEnabled = true,
                ClaimThreshold = 0.5,
                ClaimThresholdRelaxFactor = 0.8,
                ClaimThresholdFloor = 0.2,
                ClaimMaxRemovalRatio = 0.3
            },
            enabledScope: true);

        var result = await filter.FilterAsync(Request("甲公司从事软件开发。乙公司主营餐饮业务。"));

        // 首轮 0.45 < 0.5 会删掉一半；回落后保留该句，避免语义残缺。
        Assert.Equal(0, result.RemovedSentences);
        Assert.Equal("甲公司从事软件开发。乙公司主营餐饮业务。", result.Answer);
    }

    [Fact]
    public async Task 回落后仍超限应整答案回退()
    {
        var chat = new ScriptedChatClient(Json(new[] { (0, 0.05), (1, 0.05) }));
        var filter = Create(chat,
            new AiRagOptions
            {
                ClaimFilterEnabled = true,
                ClaimFilterMode = AiRagOptions.ClaimFilterModeStrict,
                ClaimThreshold = 0.5,
                ClaimThresholdRelaxFactor = 0.8,
                ClaimThresholdFloor = 0.2,
                ClaimMaxRemovalRatio = 0.3
            },
            enabledScope: true);

        var result = await filter.FilterAsync(Request("甲公司从事软件开发。乙公司主营餐饮业务。"));

        Assert.True(result.Degraded);
        Assert.Equal(AiClaimFilter.UncertainText, result.Answer);
        Assert.Equal(2, result.RemovedSentences);
    }

    [Fact]
    public async Task Warning档默认不改写原文并给出无证据提示()
    {
        var chat = new ScriptedChatClient(Json(new[] { (0, 0.9), (1, 0.1) }));
        var filter = Create(chat, new AiRagOptions
        {
            ClaimFilterEnabled = true,
            ClaimThreshold = 0.5
        }, enabledScope: true);

        var result = await filter.FilterAsync(Request("甲公司从事软件开发。乙公司主营餐饮业务。"));

        Assert.Equal("warning", result.Reason);
        Assert.Equal("甲公司从事软件开发。乙公司主营餐饮业务。", result.Answer);
        Assert.Equal(0, result.RemovedSentences);
        Assert.Contains(result.WarningList,
            item => item.Contains("乙公司主营餐饮业务", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Warning档_超出处置上限只收敛条数()
    {
        const string answer = "第一句话的内容足够长。第二句话的内容也足够长。第三句话的内容同样足够长。"
            + "第四句话的内容依然足够长。第五句话的内容还是足够长。第六句话的内容的确足够长。第七句话的内容真的足够长。";
        var chat = new ScriptedChatClient(Json(Enumerable.Range(0, 7).Select(index => (index, 0.1)).ToArray()));
        var filter = Create(chat, new AiRagOptions
        {
            ClaimFilterEnabled = true,
            ClaimThreshold = 0.5
        }, enabledScope: true);

        var result = await filter.FilterAsync(Request(answer));

        Assert.Equal(answer, result.Answer);
        Assert.Equal(6, result.WarningList.Count);
        Assert.Contains(result.WarningList, item => item.StartsWith("另有 ", StringComparison.Ordinal));
    }

    [Fact]
    public async Task 首轮不可用时重试应按单轮额度各自计时()
    {
        // 首轮输出不可用（触发重试），两轮各耗时 700ms；共享预算会让第二轮被误杀。
        var chat = new ScriptedChatClient("unused")
        {
            Replies = new Queue<string>(["这不是 JSON", Json(new[] { (0, 0.9), (1, 0.9) })]),
            DelayMilliseconds = 700
        };
        var filter = Create(chat,
            new AiRagOptions { ClaimFilterEnabled = true, ClaimTimeoutSeconds = 1, ClaimThreshold = 0.5 },
            enabledScope: true);

        var result = await filter.FilterAsync(Request("甲公司从事软件开发。乙公司主营餐饮业务。"));

        Assert.Equal(2, chat.CallCount);
        Assert.Null(result.Reason);
        Assert.Equal("甲公司从事软件开发。乙公司主营餐饮业务。", result.Answer);
    }

    [Fact]
    public async Task 解析失败应降级为原答案()
    {
        var chat = new ScriptedChatClient("这不是 JSON");
        var filter = Create(chat, new AiRagOptions { ClaimFilterEnabled = true }, enabledScope: true);

        var result = await filter.FilterAsync(Request("甲公司从事软件开发。乙公司主营餐饮业务。"));

        Assert.Equal("parse_failed", result.Reason);
        Assert.Equal("甲公司从事软件开发。乙公司主营餐饮业务。", result.Answer);
    }

    [Fact]
    public async Task 模型异常应降级为原答案且不抛出()
    {
        var chat = new ScriptedChatClient("unused") { FailWith = new HttpRequestException("上游 503") };
        var filter = Create(chat, new AiRagOptions { ClaimFilterEnabled = true }, enabledScope: true);

        var result = await filter.FilterAsync(Request("甲公司从事软件开发。乙公司主营餐饮业务。"));

        Assert.Equal("error", result.Reason);
        Assert.Equal("甲公司从事软件开发。乙公司主营餐饮业务。", result.Answer);
    }

    [Fact]
    public async Task 无可用模型应跳过判定()
    {
        var chat = new ScriptedChatClient("不应被调用");
        var registry = Substitute.For<IAiModelRegistry>();
        registry.ListEnabledAsync(Arg.Any<CancellationToken>()).Returns([]);
        var filter = Create(chat, new AiRagOptions { ClaimFilterEnabled = true }, registry, enabledScope: true);

        var result = await filter.FilterAsync(Request("甲公司从事软件开发。乙公司主营餐饮业务。"));

        Assert.Equal("model_missing", result.Reason);
        Assert.Equal(0, chat.CallCount);
    }

    [Fact]
    public async Task 显式引用句与代码块不应被改写()
    {
        var chat = new ScriptedChatClient(Json(new[] { (0, 0.05) }));
        var filter = Create(chat, new AiRagOptions { ClaimFilterEnabled = true }, enabledScope: true);

        var result = await filter.FilterAsync(
            Request("如资料[ID:1]所述，甲公司从事软件开发。`code` 示例 another sentence here。"));

        Assert.Equal("no_eligible", result.Reason);
        Assert.Equal("如资料[ID:1]所述，甲公司从事软件开发。`code` 示例 another sentence here。", result.Answer);
    }

    [Fact]
    public async Task 成功判定应按结构化调用真实用量记账()
    {
        var chat = new ScriptedChatClient(Json(new[] { (0, 0.9), (1, 0.1) }))
        {
            Usage = new UsageDetails { InputTokenCount = 123, OutputTokenCount = 45 }
        };
        var usage = Substitute.For<IAiUsageRecorder>();
        var filter = Create(chat, new AiRagOptions { ClaimFilterEnabled = true }, usageRecorder: usage,
            enabledScope: true);

        await filter.FilterAsync(Request("甲公司从事软件开发。乙公司主营餐饮业务。", userId: 7));

        // 记 0 会让 ClaimReview 场景成本归因失真：必须带首轮与重试累计的真实 token。
        await usage.Received(1).RecordAsync(Arg.Is<long>(id => id == 7),
            Arg.Is<string>(key => key == "chat"), Arg.Any<string?>(), "claim_review",
            Arg.Any<long>(), 123, 45, true, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 判定应按ClaimReview场景记账()
    {
        var chat = new ScriptedChatClient(Json(new[] { (0, 0.9), (1, 0.1) }));
        var usage = Substitute.For<IAiUsageRecorder>();
        var filter = Create(chat, new AiRagOptions { ClaimFilterEnabled = true }, usageRecorder: usage,
            enabledScope: true);

        await filter.FilterAsync(Request("甲公司从事软件开发。乙公司主营餐饮业务。", userId: 7));

        await usage.Received(1).RecordAsync(Arg.Is<long>(id => id == 7),
            Arg.Is<string>(key => key == "chat"), Arg.Any<string?>(), "claim_review",
            Arg.Any<long>(), Arg.Any<int>(), Arg.Any<int>(), true, Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("```json\n{\"items\":[{\"index\":0,\"prob\":0.9}]}\n```", 1, true)]
    [InlineData("{\"items\":[{\"index\":0,\"prob\":\"0.9\"}]}", 1, true)]
    [InlineData("{\"items\":[{\"index\":0,\"prob\":0.9}]}", 2, false)]
    [InlineData("{\"items\":[{\"index\":0,\"prob\":1.2}]}", 1, false)]
    [InlineData("{\"items\":[{\"index\":5,\"prob\":0.9}]}", 1, false)]
    [InlineData("不是 JSON", 1, false)]
    public void 概率解析应接受合法JSON并拒绝不完整输出(string raw, int count, bool valid)
    {
        var parsed = AiClaimFilter.ParseProbabilities(raw, count);

        if (valid)
        {
            Assert.NotNull(parsed);
            Assert.Equal(count, parsed!.Length);
        }
        else
        {
            Assert.Null(parsed);
        }
    }

    private static string Json((int Index, double Prob)[] items)
    {
        var body = string.Join(",", items.Select(item =>
            $"{{\"index\":{item.Index},\"prob\":{item.Prob}}}"));
        return "{\"items\":[" + body + "]}";
    }

    private static AiClaimFilterRequest Request(string answer, long userId = 1)
        => new(userId, answer, [new AiChatCitation(11, "库", 22, "文件", 33, 1, "片段", 0.9)]);

    private static AiClaimFilter Create(ScriptedChatClient chat, AiRagOptions options,
        IAiModelRegistry? registry = null, IAiUsageRecorder? usageRecorder = null, bool enabledScope = true)
    {
        var models = registry ?? Substitute.For<IAiModelRegistry>();
        if (registry is null)
        {
            models.ListEnabledAsync(Arg.Any<CancellationToken>()).Returns([Model]);
        }

        var scope = Substitute.For<IAiKnowledgeClaimFilterScope>();
        scope.IsEnabledAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(enabledScope);
        return new AiClaimFilter(models, new StubProvider(chat), Options.Create(options),
            NullLoggerFactory.Instance, [scope], usageRecorder);
    }

    private sealed class StubProvider(IChatClient client) : IAiChatClientProvider
    {
        public IChatClient GetClient(AiModelDescriptor model) => client;

        public IChatClient CreateTransient(AiModelDescriptor model) => client;

        public void Release(string modelKey)
        {
        }
    }

    private sealed class ScriptedChatClient(string reply) : IChatClient
    {
        public int CallCount { get; private set; }

        public Exception? FailWith { get; init; }

        public int DelayMilliseconds { get; init; }

        public Queue<string>? Replies { get; init; }

        public UsageDetails? Usage { get; init; }

        public async Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages,
            ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            CallCount++;
            if (DelayMilliseconds > 0)
            {
                await Task.Delay(DelayMilliseconds, cancellationToken);
            }

            await Task.Yield();
            cancellationToken.ThrowIfCancellationRequested();
            if (FailWith is not null)
            {
                throw FailWith;
            }

            var text = Replies is { Count: > 0 } ? Replies.Dequeue() : reply;
            return new ChatResponse(new ChatMessage(ChatRole.Assistant, text)) { Usage = Usage };
        }

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages, ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            CallCount++;
            await Task.Yield();
            cancellationToken.ThrowIfCancellationRequested();
            yield return new ChatResponseUpdate(ChatRole.Assistant, reply);
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
        }
    }
}
