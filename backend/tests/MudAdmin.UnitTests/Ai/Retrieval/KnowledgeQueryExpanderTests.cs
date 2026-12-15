using System.Runtime.CompilerServices;

using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using NSubstitute;

using MudAdmin.Ai;
using MudAdmin.Ai.Retrieval;
using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.UnitTests.Ai.Retrieval;

/// <summary>
/// 知识模块查询增强：配额预扣/归还与按检索场景记账口径（零产出算失败并归还）。
/// </summary>
public class KnowledgeQueryExpanderTests
{
    private const string Question = "公司考勤制度怎么规定的";

    [Fact]
    public async Task 成功扩展应保留预扣并记成功行()
    {
        var quota = ReservedQuota();
        var recorder = Substitute.For<IAiUsageRecorder>();

        var result = await Create("弹性上下班\n迟到上限", quota, recorder)
            .ExpandAsync(Question, modelKey: null, userId: 7);

        Assert.Equal(2, result.Count);
        await quota.DidNotReceive().ReleaseAsync(Arg.Any<long>(), Arg.Any<string>(),
            Arg.Any<CancellationToken>());
        await recorder.Received(1).RecordAsync(Arg.Is(7L), "chat", "fake", AiUsageScenes.Retrieval,
            Arg.Any<long>(), Arg.Is(0), Arg.Is(0), true, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 零产出应归还预扣并记失败行()
    {
        var quota = ReservedQuota();
        var recorder = Substitute.For<IAiUsageRecorder>();

        var result = await Create(string.Empty, quota, recorder)
            .ExpandAsync(Question, modelKey: null, userId: 7);

        Assert.Empty(result);
        await quota.Received(1).ReleaseAsync(7, "chat", Arg.Any<CancellationToken>());
        await recorder.Received(1).RecordAsync(Arg.Is(7L), "chat", "fake", AiUsageScenes.Retrieval,
            Arg.Any<long>(), Arg.Is(0), Arg.Is(0), false, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 调用异常应归还预扣并记失败行()
    {
        var quota = ReservedQuota();
        var recorder = Substitute.For<IAiUsageRecorder>();
        var provider = Substitute.For<IAiChatClientProvider>();
        provider.GetClient(Arg.Any<AiModelDescriptor>()).Returns(new ThrowingChatClient());
        var expander = new KnowledgeQueryExpander(Registry(), provider, Options.Create(RagOptions()),
            NullLoggerFactory.Instance, quota, slotProvider: null, recorder);

        var result = await expander.ExpandAsync(Question, modelKey: null, userId: 7);

        Assert.Empty(result);
        await quota.Received(1).ReleaseAsync(7, "chat", Arg.Any<CancellationToken>());
        await recorder.Received(1).RecordAsync(Arg.Is(7L), "chat", "fake", AiUsageScenes.Retrieval,
            Arg.Any<long>(), Arg.Is(0), Arg.Is(0), false, Arg.Any<CancellationToken>());
    }

    private static AiRagOptions RagOptions()
        => new() { QueryExpandEnabled = true, QueryExpandMaxVariants = 3, QueryExpandTimeoutSeconds = 5 };

    private static IAiQuotaReserver ReservedQuota()
    {
        var quota = Substitute.For<IAiQuotaReserver>();
        quota.TryReserveAsync(Arg.Any<long>(), Arg.Any<string>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(true);
        return quota;
    }

    private static KnowledgeQueryExpander Create(string reply, IAiQuotaReserver quota,
        IAiUsageRecorder recorder)
    {
        var provider = Substitute.For<IAiChatClientProvider>();
        provider.GetClient(Arg.Any<AiModelDescriptor>()).Returns(new ScriptedChatClient(reply));
        return new KnowledgeQueryExpander(Registry(), provider, Options.Create(RagOptions()),
            NullLoggerFactory.Instance, quota, slotProvider: null, recorder);
    }

    private static IAiModelRegistry Registry()
    {
        var registry = Substitute.For<IAiModelRegistry>();
        registry.ListEnabledAsync(Arg.Any<CancellationToken>())
            .Returns([Descriptor("chat", isDefault: true)]);
        return registry;
    }

    private static AiModelDescriptor Descriptor(string key, bool isDefault)
        => new(1, key, key, "openai", "http://localhost", "fake", "key", 30, 20, null,
            SupportsTools: false, IsDefault: isDefault, DailyQuota: 100);

    private sealed class ScriptedChatClient(string reply) : IChatClient
    {
        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages,
            ChatOptions? options = null, CancellationToken cancellationToken = default)
            => Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, reply)));

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages, ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await Task.CompletedTask;
            yield return new ChatResponseUpdate(ChatRole.Assistant, reply);
            yield break;
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
        }
    }

    private sealed class ThrowingChatClient : IChatClient
    {
        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages,
            ChatOptions? options = null, CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("模型不可用");

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages, ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await Task.CompletedTask;
            yield break;
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
        }
    }
}
