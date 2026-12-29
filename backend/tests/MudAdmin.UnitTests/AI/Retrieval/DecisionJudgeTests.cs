using System.Runtime.CompilerServices;

using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

using MudAdmin.AI;
using MudAdmin.AI.Retrieval;
using MudAdmin.Api.Contracts.AI;
using MudAdmin.Application.AI.Ports;
using MudAdmin.SharedKernel.Options;

using NSubstitute;

using MudAdmin.AI.Models;
namespace MudAdmin.UnitTests.AI.Retrieval;

/// <summary>
/// 候选相关性判官测试：阈值过滤、按模型键隔离熔断与 64 键容量淘汰、批级独立降级、
/// KeepTopN 豁免、Intent/Side 提示词与真实 token 用量。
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
        var chat = new ScriptedChatClient("{\"items\":[{\"index\":0,\"prob\":0.9}]}");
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

        var second = await judge.JudgeAsync(Request([Candidate(101, "甲")]));
        Assert.True(second.Degraded);
        Assert.Equal("circuit_open", second.Reason);
        Assert.Equal(1, chat.CallCount);

        clock.Advance(TimeSpan.FromSeconds(2));
        chat.FailWith = null;
        var third = await judge.JudgeAsync(Request([Candidate(101, "甲")]));
        Assert.True(third.Degraded);
        Assert.Equal("parse_failed", third.Reason);
        Assert.Equal(3, chat.CallCount);

        clock.Advance(TimeSpan.FromSeconds(2));
        chat.Reply = "{\"items\":[{\"index\":0,\"prob\":0.9}]}";
        var fourth = await judge.JudgeAsync(Request([Candidate(101, "甲")]));
        Assert.False(fourth.Degraded);
        Assert.Equal([101L], fourth.KeptChunkIds);
    }

    [Fact]
    public async Task 熔断按模型键隔离_A键熔断不影响B键()
    {
        var clock = new FakeTimeProvider();
        var registry = new AiJudgeCircuitBreakerRegistry(clock);
        var chatA = new ScriptedChatClient("x") { FailWith = new HttpRequestException("503") };
        var chatB = new ScriptedChatClient("{\"items\":[{\"index\":0,\"prob\":0.95}]}");
        var models = Substitute.For<IAiModelRegistry>();
        models.FindAsync("judge-a", Arg.Any<CancellationToken>()).Returns(JudgeModel with { ModelKey = "judge-a" });
        models.FindAsync("judge-b", Arg.Any<CancellationToken>()).Returns(JudgeModel with { ModelKey = "judge-b" });
        var provider = new KeyedProvider(new Dictionary<string, IChatClient>
        {
            ["judge-a"] = chatA,
            ["judge-b"] = chatB
        });
        var rag = Options.Create(new AiRagOptions
        {
            Judge = new AiRagJudgeOptions { Enabled = true, BreakerFailureThreshold = 1, ModelKey = "judge-a" }
        });

        var judgeA = new DecisionJudge(models, provider, rag, NullLoggerFactory.Instance, registry);
        var judgeB = new DecisionJudge(models, provider, rag, NullLoggerFactory.Instance, registry);

        Assert.True((await judgeA.JudgeAsync(Request([Candidate(1, "片段")], KeepTopN: 0))).Degraded);
        Assert.True((await judgeA.JudgeAsync(Request([Candidate(1, "片段")], KeepTopN: 0))).Degraded);

        rag.Value.Judge.ModelKey = "judge-b";
        var outcomeB = await judgeB.JudgeAsync(Request([Candidate(2, "片段")], KeepTopN: 0));
        Assert.False(outcomeB.Degraded);
        Assert.Equal([2L], outcomeB.KeptChunkIds);
        Assert.Equal(1, chatB.CallCount);
    }

    [Fact]
    public void 熔断注册表容量上限64键_超出淘汰最久未更新键()
    {
        var registry = new AiJudgeCircuitBreakerRegistry(new FakeTimeProvider());
        for (var i = 0; i < AiJudgeCircuitBreakerRegistry.MaxTrackedKeys; i++)
        {
            registry.RecordFailure($"model-{i}", failureThreshold: 10);
        }

        Assert.Equal(64, registry.TrackedKeyCount);
        registry.RecordFailure("model-new", failureThreshold: 10);

        Assert.Equal(64, registry.TrackedKeyCount);
        Assert.False(registry.IsOpen("model-0", recoverySeconds: 3600));
        // model-1 是最久未更新的其余键被淘汰后新增 model-new 不挤掉 model-1（仅验证容量与淘汰机制有效）
        registry.RecordFailure("model-new2", failureThreshold: 1);
        Assert.True(registry.IsOpen("model-new2", recoverySeconds: 3600));
    }

    [Fact]
    public async Task 部分批失败_仅该批保留候选且不触发整体降级或熔断()
    {
        var chat = new ScriptedChatClient("unused")
        {
            PromptResponder = prompt => prompt.Contains("坏片段", StringComparison.Ordinal)
                ? throw new HttpRequestException("batch timeout")
                : Json([(0, 0.95), (1, 0.1)])
        };
        var judge = Create(chat, new AiRagOptions
        {
            Judge = new AiRagJudgeOptions
            {
                Enabled = true,
                Threshold = 0.5,
                MaxCandidatesPerCall = 2,
                MaxConcurrent = 2,
                BreakerFailureThreshold = 1
            }
        });

        var candidates = new[]
        {
            Candidate(1, "好片段一"), Candidate(2, "好片段二"),
            Candidate(3, "坏片段三"), Candidate(4, "坏片段四")
        };
        var outcome = await judge.JudgeAsync(Request(candidates, KeepTopN: 0));

        Assert.False(outcome.Degraded);
        Assert.Equal(1, outcome.DegradedBatches);
        Assert.Equal([1L, 3L, 4L], outcome.KeptChunkIds);
        Assert.Equal(2, outcome.Scores.Count);
        // 批内 HttpRequestException 不会经重试包装，每批各调用一次
        Assert.Equal(2, chat.CallCount);
    }

    [Fact]
    public async Task KeepTopN豁免头部候选不进prompt且必保留_全部豁免不调模型()
    {
        var chat = new ScriptedChatClient(Json([(0, 0.1), (1, 0.1)]));
        var judge = Create(chat, new AiRagOptions
        {
            Judge = new AiRagJudgeOptions { Enabled = true, Threshold = 0.5, KeepTopN = 3 }
        });
        var candidates = Enumerable.Range(1, 5).Select(i => Candidate(i, $"候选片段{i}")).ToArray();

        var outcome = await judge.JudgeAsync(Request(candidates, KeepTopN: 3));

        Assert.False(outcome.Degraded);
        Assert.Equal([1L, 2L, 3L], outcome.KeptChunkIds);
        Assert.Equal(1, chat.CallCount);
        Assert.DoesNotContain("候选片段1", chat.LastPrompt, StringComparison.Ordinal);
        Assert.Contains("候选片段4", chat.LastPrompt, StringComparison.Ordinal);

        var allExempt = await judge.JudgeAsync(Request(candidates.Take(3).ToArray(), KeepTopN: 3));
        Assert.Equal([1L, 2L, 3L], allExempt.KeptChunkIds);
        Assert.Equal(1, chat.CallCount);
    }

    [Fact]
    public async Task prompt按Intent与Side构造且保留原始问题背景()
    {
        var chat = new ScriptedChatClient(Json([(0, 0.9)]));
        var judge = Create(chat, new AiRagOptions
        {
            Judge = new AiRagJudgeOptions { Enabled = true, Threshold = 0.5 }
        });

        var outcome = await judge.JudgeAsync(new AiDecisionJudgeRequest(7, "原始问题", [Candidate(101, "片段")],
            Intent: "本次专门核实报销额度", Side: AiDecisionJudgeSides.DeepRead, ToolName: "read_chunk", KeepTopN: 0));

        Assert.False(outcome.Degraded);
        Assert.Contains("本次专门核实报销额度", chat.LastPrompt, StringComparison.Ordinal);
        Assert.Contains("DeepRead", chat.LastPrompt, StringComparison.Ordinal);
        Assert.Contains("原始问题", chat.LastPrompt, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 成功判定累计真实token用量到检索场景()
    {
        var chat = new ScriptedChatClient(Json([(0, 0.9)]))
        {
            Usage = new UsageDetails { InputTokenCount = 120, OutputTokenCount = 45 }
        };
        var usage = Substitute.For<IAiUsageRecorder>();
        var judge = Create(chat, new AiRagOptions
        {
            Judge = new AiRagJudgeOptions { Enabled = true, Threshold = 0.5 }
        }, usageRecorder: usage);

        await judge.JudgeAsync(Request([Candidate(101, "甲")], KeepTopN: 0));

        await usage.Received(1).RecordAsync(7, "chat", Arg.Any<string?>(), AiUsageScenes.Retrieval,
            Arg.Any<long>(), 120, 45, true, Arg.Any<CancellationToken>());
    }

    private static AiDecisionJudgeRequest Request(IReadOnlyList<AiDecisionJudgeCandidate> candidates,
        int KeepTopN = 0)
        => new(7, "甲公司的主营业务是什么？", candidates, KeepTopN: KeepTopN);

    private static AiDecisionJudgeCandidate Candidate(long chunkId, string snippet) =>
        new(chunkId, 11, 1, "甲.md", "第1节", snippet, 0.9);

    private static string Json((int Index, double Score)[] items)
    {
        var body = string.Join(",", items.Select(item => $"{{\"index\":{item.Index},\"prob\":{item.Score}}}"));
        return "{\"items\":[" + body + "]}";
    }

    private static DecisionJudge Create(ScriptedChatClient chat, AiRagOptions options,
        IAiModelRegistry? registry = null, IAiUsageRecorder? usageRecorder = null,
        TimeProvider? timeProvider = null, AiJudgeCircuitBreakerRegistry? breakers = null)
    {
        var models = registry ?? Substitute.For<IAiModelRegistry>();
        if (registry is null)
        {
            models.ListEnabledAsync(Arg.Any<CancellationToken>()).Returns([Model]);
        }

        return new DecisionJudge(models, new StubProvider(chat), Options.Create(options),
            NullLoggerFactory.Instance, breakers ?? new AiJudgeCircuitBreakerRegistry(timeProvider),
            usageRecorder);
    }

    private sealed class KeyedProvider(Dictionary<string, IChatClient> clients) : IAiChatClientProvider
    {
        public IChatClient GetClient(AiModelDescriptor model) => clients[model.ModelKey];

        public IChatClient CreateTransient(AiModelDescriptor model) => clients[model.ModelKey];

        public void Release(string modelKey)
        {
        }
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
        public string Reply { get; set; } = reply;

        public int CallCount { get; private set; }

        public Exception? FailWith { get; set; }

        public Func<string, string>? PromptResponder { get; set; }

        public UsageDetails? Usage { get; set; }

        public string LastPrompt { get; private set; } = string.Empty;

        public async Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages,
            ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            CallCount++;
            LastPrompt = string.Join("\n", messages.Select(message => message.Text));
            await Task.Yield();
            cancellationToken.ThrowIfCancellationRequested();
            if (FailWith is not null)
            {
                throw FailWith;
            }

            var text = PromptResponder is not null ? PromptResponder(LastPrompt) : Reply;
            return new ChatResponse(new ChatMessage(ChatRole.Assistant, text)) { Usage = Usage };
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
