using System.Runtime.CompilerServices;

using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;

using NSubstitute;

using MudAdmin.AI;
using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.Ai.Ports;

using MudAdmin.AI.Models;
using MudAdmin.AI.Retrieval;
namespace MudAdmin.UnitTests.Ai.Retrieval;

/// <summary>
/// 区域语义描述：按索引场景记账（零产出/异常记失败行）；非对话链路不占对话配额。
/// </summary>
public class DocumentRegionDescriberTests
{
    private static readonly byte[] Image = [1, 2, 3];

    [Fact]
    public async Task 成功描述应记成功行()
    {
        var recorder = Substitute.For<IAiUsageRecorder>();
        var result = await Create("某系统架构图", recorder).DescribeAsync(Image, modelKey: null);

        Assert.Equal("某系统架构图", result);
        await recorder.Received(1).RecordAsync(Arg.Is(0L), "vl", "fake", AiUsageScenes.Index,
            Arg.Any<long>(), Arg.Any<int>(), Arg.Any<int>(), true, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 零产出应记失败行()
    {
        var recorder = Substitute.For<IAiUsageRecorder>();

        var result = await Create(string.Empty, recorder).DescribeAsync(Image, modelKey: null);

        Assert.Null(result);
        await recorder.Received(1).RecordAsync(Arg.Is(0L), "vl", "fake", AiUsageScenes.Index,
            Arg.Any<long>(), Arg.Is(0), Arg.Is(0), false, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 调用异常应记失败行()
    {
        var recorder = Substitute.For<IAiUsageRecorder>();
        var provider = Substitute.For<IAiChatClientProvider>();
        provider.GetClient(Arg.Any<AiModelDescriptor>()).Returns(new ThrowingChatClient());
        var describer = new DocumentRegionDescriber(Registry(), provider,
            NullLogger<DocumentRegionDescriber>.Instance, usageRecorder: recorder);

        var result = await describer.DescribeAsync(Image, modelKey: null);

        Assert.Null(result);
        await recorder.Received(1).RecordAsync(Arg.Is(0L), "vl", "fake", AiUsageScenes.Index,
            Arg.Any<long>(), Arg.Is(0), Arg.Is(0), false, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 调用方取消应上抛且不落失败行()
    {
        var recorder = Substitute.For<IAiUsageRecorder>();
        var provider = Substitute.For<IAiChatClientProvider>();
        provider.GetClient(Arg.Any<AiModelDescriptor>()).Returns(new CancellingChatClient());
        var describer = new DocumentRegionDescriber(Registry(), provider,
            NullLogger<DocumentRegionDescriber>.Instance, usageRecorder: recorder);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            describer.DescribeAsync(Image, modelKey: null, ct: cancellation.Token));

        await recorder.DidNotReceive().RecordAsync(Arg.Any<long>(), Arg.Any<string>(), Arg.Any<string>(),
            Arg.Any<string>(), Arg.Any<long>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<bool>(),
            Arg.Any<CancellationToken>());
    }

    private static DocumentRegionDescriber Create(string reply, IAiUsageRecorder recorder)
    {
        var provider = Substitute.For<IAiChatClientProvider>();
        provider.GetClient(Arg.Any<AiModelDescriptor>()).Returns(new ScriptedChatClient(reply));
        return new DocumentRegionDescriber(Registry(), provider,
            NullLogger<DocumentRegionDescriber>.Instance, usageRecorder: recorder);
    }

    private static IAiModelRegistry Registry()
    {
        var registry = Substitute.For<IAiModelRegistry>();
        registry.ListEnabledAsync(Arg.Any<CancellationToken>())
            .Returns([Descriptor("vl", isDefault: true)]);
        return registry;
    }

    private static AiModelDescriptor Descriptor(string key, bool isDefault)
        => new(1, key, key, "openai", "http://localhost", "fake", "key", 30, 20, null,
            SupportsTools: false, IsDefault: isDefault, SupportsVision: true);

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
            yield break;
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
        }
    }

    private sealed class CancellingChatClient : IChatClient
    {
        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages,
            ChatOptions? options = null, CancellationToken cancellationToken = default)
            => Task.FromCanceled<ChatResponse>(cancellationToken);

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
