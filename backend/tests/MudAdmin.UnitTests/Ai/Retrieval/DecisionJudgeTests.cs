using System.Runtime.CompilerServices;

using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

using MudAdmin.AI;
using MudAdmin.AI.Retrieval;
using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.SharedKernel.Options;

using NSubstitute;

namespace MudAdmin.UnitTests.Ai.Retrieval;

/// <summary>
/// 候选相关性判官测试：阈值过滤、失败即全部保留、模型键优先级、
/// 连续失败熔断与恢复期语义（用 FakeTimeProvider 保证确定性）。
/// </summary>
public sealed class DecisionJudgeTests
{
    private static readonly AiModelDescriptor Model = new(
        1, "chat", "对话模型", "openai", "https://example.invalid/v1", "gpt-4o", "sk-test",
        30, 20, null, true, true);

    private static readonly AiModelDescriptor JudgeModel = new(
        2, "judge-x", "判官模型", "openai", "https://example.invalid/v1", "gpt-4o-mini", "sk-judge",
        30, 20, null, true, false);

    [Fact]
    public async Task 开关关闭_全部保留且不调用模型()
    {
        var chat = new ScriptedChatClient("{\"items\":[{\"index\":0,\"score\":0.9}]}");
        var judge = Create(chat, new AiRagOptions
        {
            Judge = new AiRagJudgeOptions { Enabled = false, Threshold = 0.5 }
        });

        var outcome = await judge.JudgeAsync(Request([Candidate(101, "片段")]));

        Assert.False(outcome.Degraded);
        Assert.Equal("disabled", outcome.Reason);
        Assert.Equal([101L], outcome.KeptChunkIds);
        Assert.Equal(0, chat.CallCount);
    }

    [Fact]
    public async Task 空候选_直接返回empty()
    {
        var chat = new ScriptedChatClient("不应被调用");
        var judge = Create(chat, new AiRagOptions());

        var outcome = await judge.JudgeAsync(Request([]));

        Assert.False(outcome.Degraded);
        Assert.Equal("empty", outcome.Reason);
        Assert.Empty(outcome.KeptChunkIds);
        Assert.Equal(0, chat.CallCount);
    }

    [Fact]
    public async Task 按阈值过滤并回传诊断分数()
    {
        var chat = new ScriptedChatClient(Json(new[] { (0, 0.9), (1, 0.1) }));
        var usage = Substitute.For<IAiUsageRecorder>();
        var judge = Create(chat, new AiRagOptions
        {
            Judge = new AiRagJudgeOptions { Enabled = true, Threshold = 0.5 }
        }, usageRecorder: usage);

        var outcome = await judge.JudgeAsync(Request([Candidate(101, "甲"), Candidate(102, "乙")]));

        Assert.False(outcome.Degraded);
        Assert.Null(outcome.Reason);
        Assert.Equal([101L], outcome.KeptChunkIds);
        Assert.Equal(2, outcome.Scores.Count);
        Assert.Equal(0.9, outcome.Scores.Single(score => score.ChunkId == 101).Score);
        await usage.Received(1).RecordAsync(Arg.Any<long>(), Arg.Is<string>(key => key == "chat"),
            Arg.Any<string?>(), "retrieval", Arg.Any<long>(), Arg.Any<int>(), Arg.Any<int>(), true,
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 输出不可解析_降级为全部保留()
    {
        var chat = new ScriptedChatClient("这不是 JSON");
        var judge = Create(chat, new AiRagOptions
        {
            Judge = new AiRagJudgeOptions
            {
                Enabled = true,
                Threshold = 0.5,
                BreakerFailureThreshold = 100
            }
        });

        var outcome = await judge.JudgeAsync(Request([Candidate(101, "甲"), Candidate(102, "乙")]));

        Assert.True(outcome.Degraded);
        Assert.Equal("parse_failed", outcome.Reason);
        Assert.Equal([101L, 102L], outcome.KeptChunkIds);
        Assert.Empty(outcome.Scores);
    }

    [Fact]
    public async Task 无可用模型_降级为全部保留()
    {
        var chat = new ScriptedChatClient("不应被调用");
        var registry = Substitute.For<IAiModelRegistry>();
        registry.ListEnabledAsync(Arg.Any<CancellationToken>()).Returns([]);
        var judge = Create(chat, new AiRagOptions(), registry);

        var outcome = await judge.JudgeAsync(Request([Candidate(101, "甲")]));

        Assert.True(outcome.Degraded);
        Assert.Equal("model_missing", outcome.Reason);
        Assert.Equal([101L], outcome.KeptChunkIds);
        Assert.Equal(0, chat.CallCount);
    }

    [Fact]
    public async Task 配置模型键优先于默认模型()
    {
        var chat = new ScriptedChatClient(Json(new[] { (0, 0.9) }));
        var registry = Substitute.For<IAiModelRegistry>();
        registry.FindAsync("judge-x", Arg.Any<CancellationToken>()).Returns(JudgeModel);
        registry.ListEnabledAsync(Arg.Any<CancellationToken>()).Returns([]);
        var judge = Create(chat, new AiRagOptions
        {
            Judge = new AiRagJudgeOptions { Enabled = true, Threshold = 0.5, ModelKey = "judge-x" }
        }, registry);

        var outcome = await judge.JudgeAsync(Request([Candidate(101, "甲")]));

        Assert.False(outcome.Degraded);
        await registry.Received(1).FindAsync("judge-x", Arg.Any<CancellationToken>());
        await registry.DidNotReceive().ListEnabledAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 连续失败熔断_恢复期内直接全部保留_到期后放行()
    {
        var clock = new FakeTimeProvider();
        var chat = new ScriptedChatClient("这不是 JSON") { FailWith = new HttpRequestException("上游 503") };
        var judge = Create(chat, new AiRagOptions
        {
            Judge = new AiRagJudgeOptions
            {
                Enabled = true,
                Threshold = 0.5,
                BreakerFailureThreshold = 1,
                BreakerRecoverySeconds = 1
            }
        }, timeProvider: clock);

        var first = await judge.JudgeAsync(Request([Candidate(101, "甲")]));
        Assert.True(first.Degraded);
        Assert.Equal("error", first.Reason);

        // 恢复期内不再触达模型，直接全部保留。
        var second = await judge.JudgeAsync(Request([Candidate(101, "甲")]));
        Assert.True(second.Degraded);
        Assert.Equal("circuit_open", second.Reason);
        Assert.Equal(1, chat.CallCount);

        // 到期放行一次试探；调用恢复但输出不可解析则继续降级并再次熔断。
        // 输出不可解析会按统一口径再试一次，故本轮累计调用两次。
        clock.Advance(TimeSpan.FromSeconds(2));
        chat.FailWith = null;
        var third = await judge.JudgeAsync(Request([Candidate(101, "甲")]));
        Assert.True(third.Degraded);
        Assert.Equal("parse_failed", third.Reason);
        Assert.Equal(3, chat.CallCount);

        // 再次到期后给出合法输出：重置熔断并正常服务，避免污染后续用例。
        clock.Advance(TimeSpan.FromSeconds(2));
        chat.Reply = "{\"items\":[{\"index\":0,\"prob\":0.9}]}";
        var fourth = await judge.JudgeAsync(Request([Candidate(101, "甲")]));
        Assert.False(fourth.Degraded);
        Assert.Equal([101L], fourth.KeptChunkIds);
    }

    private static AiDecisionJudgeRequest Request(IReadOnlyList<AiDecisionJudgeCandidate> candidates)
        => new(7, "甲公司的主营业务是什么？", candidates);

    private static AiDecisionJudgeCandidate Candidate(long chunkId, string snippet) =>
        new(chunkId, 11, 1, "甲.md", "第1节", snippet, 0.9);

    private static string Json((int Index, double Score)[] items)
    {
        var body = string.Join(",", items.Select(item => $"{{\"index\":{item.Index},\"prob\":{item.Score}}}"));
        return "{\"items\":[" + body + "]}";
    }

    private static DecisionJudge Create(ScriptedChatClient chat, AiRagOptions options,
        IAiModelRegistry? registry = null, IAiUsageRecorder? usageRecorder = null,
        TimeProvider? timeProvider = null)
    {
        var models = registry ?? Substitute.For<IAiModelRegistry>();
        if (registry is null)
        {
            models.ListEnabledAsync(Arg.Any<CancellationToken>()).Returns([Model]);
        }

        return new DecisionJudge(models, new StubProvider(chat), Options.Create(options),
            NullLoggerFactory.Instance, usageRecorder, timeProvider);
    }

    private sealed class StubProvider(IChatClient client) : IAiChatClientProvider
    {
        public IChatClient GetClient(AiModelDescriptor model) => client;

        public IChatClient CreateTransient(AiModelDescriptor model) => client;

        public void Release(string modelKey)
        {
        }
    }

    private sealed class ScriptedChatClient : IChatClient
    {
        public ScriptedChatClient(string reply) => Reply = reply;

        public string Reply { get; set; }

        public int CallCount { get; private set; }

        public Exception? FailWith { get; set; }

        public async Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages,
            ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            CallCount++;
            await Task.Yield();
            cancellationToken.ThrowIfCancellationRequested();
            if (FailWith is not null)
            {
                throw FailWith;
            }

            return new ChatResponse(new ChatMessage(ChatRole.Assistant, Reply));
        }

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages, ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            CallCount++;
            await Task.Yield();
            cancellationToken.ThrowIfCancellationRequested();
            yield return new ChatResponseUpdate(ChatRole.Assistant, Reply);
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
        }
    }
}
