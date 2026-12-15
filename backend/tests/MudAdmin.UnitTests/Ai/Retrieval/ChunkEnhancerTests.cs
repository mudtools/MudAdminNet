using System.Runtime.CompilerServices;

using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using NSubstitute;

using MudAdmin.Ai;
using MudAdmin.Ai.Retrieval;
using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.UnitTests.Ai.Retrieval;

/// <summary>
/// 索引期分块增强（FR-C1/C2）：prompt 输出解析、预算与失败降级。
/// </summary>
public class ChunkEnhancerTests
{
    [Fact]
    public async Task 关键词输出应按逗号切分且问题默认关闭()
    {
        var enhancer = Create("关键词A, 关键词B\n关键词C", out var client);

        var result = await enhancer.EnhanceAsync(new AiKnowledgeChunkEnhanceRequest(
            ["第一段正文", "第二段正文"], 7, 2));

        Assert.Equal(2, result.Items.Count);
        Assert.Equal("关键词A,关键词B", result.Items[0].Keywords);
        Assert.Null(result.Items[0].Questions);
        Assert.Null(result.Note);
        Assert.Equal(2, client.CallCount);
    }

    [Fact]
    public async Task 问题输出应逐行解析且去重()
    {
        var options = new AiOptions
        {
            Rag = new AiRagOptions { AutoKeywords = false, AutoQuestions = true, AutoQuestionsTopN = 3 }
        };
        var enhancer = Create("1. 如何分配权限？\n2. 如何分配权限？\n权限如何校验？", out var client, options);

        var result = await enhancer.EnhanceAsync(new AiKnowledgeChunkEnhanceRequest(
            ["权限说明"], 7, 1));

        Assert.Equal("如何分配权限？\n权限如何校验？", result.Items[0].Questions);
        Assert.Null(result.Items[0].Keywords);
        Assert.Equal(1, client.CallCount);
    }

    [Fact]
    public async Task 无默认对话模型时应留空并返回注记()
    {
        var repository = Substitute.For<ISysAiModelRepository>();
        repository.GetDefaultAsync(AiModelTypes.Chat, Arg.Any<CancellationToken>())
            .Returns((SysAiModel?)null);
        var enhancer = new ChunkEnhancer(repository, Substitute.For<IAiChatClientProvider>(),
            Options.Create(new AiOptions()), NullLogger<ChunkEnhancer>.Instance);

        var result = await enhancer.EnhanceAsync(new AiKnowledgeChunkEnhanceRequest(
            ["正文"], 7, 1));

        Assert.Null(result.Items[0].Keywords);
        Assert.Contains("未配置默认对话模型", result.Note);
    }

    [Fact]
    public async Task 超出块数预算时应留空并返回注记()
    {
        var enhancer = Create("关键词A", out _);

        var result = await enhancer.EnhanceAsync(new AiKnowledgeChunkEnhanceRequest(
            ["正文一", "正文二"], 7, 1));

        Assert.Equal("关键词A", result.Items[0].Keywords);
        Assert.Null(result.Items[1].Keywords);
        Assert.Contains("增强块数上限", result.Note);
    }

    [Fact]
    public async Task 配额不足时应跳过调用并留空注记()
    {
        var quota = Substitute.For<IAiQuotaReserver>();
        quota.TryReserveAsync(Arg.Any<long>(), Arg.Any<string>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(false);
        var enhancer = Create("关键词A", out var client, quotaReserver: quota, dailyQuota: 100);

        var result = await enhancer.EnhanceAsync(new AiKnowledgeChunkEnhanceRequest(
            ["正文"], 7, 1));

        Assert.Null(result.Items[0].Keywords);
        Assert.Contains("模型配额不足", result.Note);
        Assert.Equal(0, client.CallCount);
    }

    [Fact]
    public async Task 调用失败应归还已预扣配额()
    {
        var quota = Substitute.For<IAiQuotaReserver>();
        quota.TryReserveAsync(Arg.Any<long>(), Arg.Any<string>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(true);
        var enhancer = Create("关键词A", out _, quotaReserver: quota, dailyQuota: 100,
            clientFactory: () => new ThrowingChatClient());

        var result = await enhancer.EnhanceAsync(new AiKnowledgeChunkEnhanceRequest(
            ["正文"], 7, 1));

        Assert.Null(result.Items[0].Keywords);
        Assert.Contains("部分分块增强失败", result.Note);
        await quota.Received(1).ReleaseAsync(7, "chat", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 单块超时应归还配额并按索引场景记失败行()
    {
        var quota = Substitute.For<IAiQuotaReserver>();
        quota.TryReserveAsync(Arg.Any<long>(), Arg.Any<string>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(true);
        var recorder = Substitute.For<IAiUsageRecorder>();
        var enhancer = Create("关键词A", out _, options: new AiOptions
        {
            Rag = new AiRagOptions
            {
                AutoKeywords = true,
                AutoQuestions = false,
                AutoKeywordsTopN = 2,
                EnhanceConcurrency = 1,
                EnhanceTimeoutSeconds = 30,
                EnhancePerChunkTimeoutSeconds = 1
            }
        }, quotaReserver: quota, dailyQuota: 100,
            clientFactory: () => new BlockingChatClient(), usageRecorder: recorder);

        var result = await enhancer.EnhanceAsync(new AiKnowledgeChunkEnhanceRequest(
            ["正文"], 7, 1));

        Assert.Null(result.Items[0].Keywords);
        Assert.Contains("部分分块增强失败", result.Note);
        await quota.Received(1).ReleaseAsync(7, "chat", Arg.Any<CancellationToken>());
        await recorder.Received(1).RecordAsync(7, "chat", "fake", AiUsageScenes.Index,
            Arg.Any<long>(), 0, 0, false, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 总时长预算耗尽时应保留已完成块()
    {
        var enhancer = Create("关键词A", out _, options: new AiOptions
        {
            Rag = new AiRagOptions
            {
                AutoKeywords = true,
                AutoQuestions = false,
                AutoKeywordsTopN = 2,
                EnhanceConcurrency = 1,
                EnhanceTimeoutSeconds = 1,
                EnhancePerChunkTimeoutSeconds = 60
            }
        }, clientFactory: () => new BlockingAfterFirstChatClient("关键词A"));

        var result = await enhancer.EnhanceAsync(new AiKnowledgeChunkEnhanceRequest(
            ["正文一", "正文二"], 7, 2));

        Assert.Equal("关键词A", result.Items[0].Keywords);
        Assert.Null(result.Items[1].Keywords);
        Assert.Contains("增强总时长超出预算", result.Note);
    }

    private static ChunkEnhancer Create(string reply, out ScriptedChatClient client,
        AiOptions? options = null, IAiQuotaReserver? quotaReserver = null, int dailyQuota = 0,
        Func<IChatClient>? clientFactory = null, IAiUsageRecorder? usageRecorder = null)
    {
        var repository = Substitute.For<ISysAiModelRepository>();
        repository.GetDefaultAsync(AiModelTypes.Chat, Arg.Any<CancellationToken>())
            .Returns(new SysAiModel
            {
                Id = 1,
                ModelKey = "chat",
                ModelType = AiModelTypes.Chat,
                BaseUrl = "http://localhost",
                ModelName = "fake",
                ApiKey = "key",
                TimeoutSeconds = 30,
                MaxContextMessages = 20,
                Temperature = 0.2,
                TopP = 0.9,
                MaxOutputTokens = 256,
                DailyQuota = dailyQuota
            });
        client = new ScriptedChatClient(reply);
        var provider = Substitute.For<IAiChatClientProvider>();
        provider.GetClient(Arg.Any<AiModelDescriptor>()).Returns(clientFactory?.Invoke() ?? client);
        options ??= new AiOptions
        {
            Rag = new AiRagOptions
            {
                AutoKeywords = true,
                AutoQuestions = false,
                AutoKeywordsTopN = 2,
                EnhanceConcurrency = 1,
                EnhanceTimeoutSeconds = 30,
                EnhancePerChunkTimeoutSeconds = 10
            }
        };
        return new ChunkEnhancer(repository, provider, Options.Create(options),
            NullLogger<ChunkEnhancer>.Instance, quotaReserver, usageRecorder);
    }

    private sealed class ScriptedChatClient(string reply) : IChatClient
    {
        public int CallCount { get; private set; }

        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages,
            ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            CallCount++;
            return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, reply)));
        }

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages, ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await Task.CompletedTask;
            yield return new ChatResponseUpdate(ChatRole.Assistant, reply);
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
        }
    }

    /// <summary>调用即抛异常：验证失败后归还预扣配额且不击穿索引主链路。</summary>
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

    /// <summary>调用即挂起到取消：验证单块超时按失败记账。</summary>
    private sealed class BlockingChatClient : IChatClient
    {
        public async Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages,
            ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return new ChatResponse(new ChatMessage(ChatRole.Assistant, "关键词A"));
        }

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

    /// <summary>首块立即返回，其后一直挂到取消：验证总时长预算耗尽时已完成块的结果被保留。</summary>
    private sealed class BlockingAfterFirstChatClient(string reply) : IChatClient
    {
        private int _calls;

        public async Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages,
            ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            if (Interlocked.Increment(ref _calls) == 1)
            {
                return new ChatResponse(new ChatMessage(ChatRole.Assistant, reply));
            }
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return new ChatResponse(new ChatMessage(ChatRole.Assistant, reply));
        }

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
