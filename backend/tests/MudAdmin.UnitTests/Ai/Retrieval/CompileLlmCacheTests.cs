using System.Runtime.CompilerServices;

using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using MudAdmin.AI;
using MudAdmin.AI.Retrieval;
using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.AI;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Options;

using NSubstitute;

using MudAdmin.AI.Models;
namespace MudAdmin.UnitTests.Ai.Retrieval;

/// <summary>
/// 编译 LLM 缓存模型侧接入测试：Wiki/Claim/图谱抽取/合并裁决四链路的读写时机、
/// 命中免调模型且不记账、失败与降级注记不写缓存、开关与缓存故障降级及场景归因。
/// </summary>
public sealed class CompileLlmCacheTests
{
    private static readonly AiModelDescriptor Model = new(
        1, "chat", "对话模型", "openai", "https://example.invalid/v1", "gpt-4o", "sk-test",
        30, 20, null, true, true);

    [Fact]
    public void 缓存键应由kind模型提示词版本与输入哈希共同决定()
    {
        var baseline = CompileLlmCacheHelper.BuildKey("wiki", "chat", "v1", "正文甲");
        Assert.Equal(64, baseline.Length);
        Assert.Equal(baseline, CompileLlmCacheHelper.BuildKey("wiki", "chat", "v1", "正文甲"));
        Assert.Matches("^[0-9a-f]{64}$", baseline);

        Assert.NotEqual(baseline, CompileLlmCacheHelper.BuildKey("claim", "chat", "v1", "正文甲"));
        Assert.NotEqual(baseline, CompileLlmCacheHelper.BuildKey("wiki", "chat-2", "v1", "正文甲"));
        Assert.NotEqual(baseline, CompileLlmCacheHelper.BuildKey("wiki", "chat", "v2", "正文甲"));
        Assert.NotEqual(baseline, CompileLlmCacheHelper.BuildKey("wiki", "chat", "v1", "正文乙"));
    }

    [Fact]
    public async Task Wiki首次成功写缓存二次命中不调模型不重复记账()
    {
        var chat = new ScriptedChatClient("{\"summary\":\"缓存摘要\",\"keywords\":\"甲\"}");
        var cache = new MemoryCompileCache();
        var usage = Substitute.For<IAiUsageRecorder>();
        var summarizer = CreateWiki(chat, cache, usage);

        var first = await summarizer.SummarizeAsync(new AiKnowledgeWikiRequest(7, "标题", "正文", null));
        var second = await summarizer.SummarizeAsync(new AiKnowledgeWikiRequest(7, "标题", "正文", null));

        Assert.Equal("缓存摘要", first.Summary);
        Assert.Equal("缓存摘要", second.Summary);
        Assert.Equal(1, chat.CallCount);
        Assert.Equal(1, cache.SetCalls);
        Assert.Equal(2, cache.GetCalls);
        var entry = Assert.Single(cache.Entries.Values);
        Assert.Equal("wiki", entry.Kind);
        Assert.Equal(AiKnowledgeCompilePromptVersions.WikiV1, entry.PromptVersion);
        Assert.InRange((entry.ExpiresAtUtc - DateTime.UtcNow).TotalDays, 29.9, 30.1);
        await usage.Received(1).RecordAsync(Arg.Any<long>(), "chat", Arg.Any<string?>(), AiUsageScenes.Compile,
            Arg.Any<long>(), Arg.Any<int>(), Arg.Any<int>(), true, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Wiki缓存开关关闭或结果降级时不写缓存且每次调模型()
    {
        var chat = new ScriptedChatClient("{\"other\":1}");
        var cache = new MemoryCompileCache();
        var enabled = CreateWiki(chat, cache, usageRecorder: null);
        var degraded = await enabled.SummarizeAsync(new AiKnowledgeWikiRequest(7, "标题", "正文", null));
        Assert.Null(degraded.Summary);
        Assert.Equal(0, cache.SetCalls);

        var disabledCache = new MemoryCompileCache();
        var chat2 = new ScriptedChatClient("{\"summary\":\"摘要\"}");
        var rag = new AiRagOptions();
        rag.Compile.Cache.Enabled = false;
        var summarizer = new KnowledgeWikiSummarizer(Registry(), new StubProvider(chat2),
            NullLoggerFactory.Instance, [disabledCache], Options.Create(rag), TimeProvider.System);
        await summarizer.SummarizeAsync(new AiKnowledgeWikiRequest(7, "标题", "正文", null));
        await summarizer.SummarizeAsync(new AiKnowledgeWikiRequest(7, "标题", "正文", null));
        Assert.Equal(0, disabledCache.GetCalls);
        Assert.Equal(0, disabledCache.SetCalls);
        Assert.Equal(2, chat2.CallCount);
    }

    [Fact]
    public async Task Claim抽取支持字符串chunkId且成功写缓存命中复用()
    {
        var chat = new ScriptedChatClient("{\"claims\":[{\"chunk_id\":\"101\",\"statement\":\"温度达标\",\"quote\":\"25℃\"}]}");
        var cache = new MemoryCompileCache();
        var usage = Substitute.For<IAiUsageRecorder>();
        var extractor = new KnowledgeClaimExtractor(Registry(), new StubProvider(chat),
            NullLoggerFactory.Instance, [cache], Options.Create(new AiRagOptions()), TimeProvider.System, usage);
        var request = new AiKnowledgeClaimExtractRequest(7, 1, 11, [new AiKnowledgeClaimExtractChunk(101, "25℃", null)]);

        var first = await extractor.ExtractAsync(request);
        var second = await extractor.ExtractAsync(request);

        Assert.True(first.Succeeded);
        Assert.Equal(101, Assert.Single(first.Claims).ChunkId);
        Assert.Equal(101, Assert.Single(second.Claims).ChunkId);
        Assert.Equal(1, chat.CallCount);
        Assert.Equal(1, cache.SetCalls);
        Assert.Equal("claim", Assert.Single(cache.Entries.Values).Kind);
        await usage.Received(1).RecordAsync(7, "chat", Arg.Any<string?>(), AiUsageScenes.Compile,
            Arg.Any<long>(), Arg.Any<int>(), Arg.Any<int>(), true, Arg.Any<CancellationToken>());

        var badChat = new ScriptedChatClient("无法解析为对象的回复");
        var badCache = new MemoryCompileCache();
        var badExtractor = new KnowledgeClaimExtractor(Registry(), new StubProvider(badChat),
            NullLoggerFactory.Instance, [badCache], Options.Create(new AiRagOptions()), TimeProvider.System);
        var bad = await badExtractor.ExtractAsync(request);
        Assert.False(bad.Succeeded);
        Assert.Equal(0, badCache.SetCalls);
    }

    [Fact]
    public async Task 合并裁决成功写缓存命中复用并按Graph场景记账()
    {
        var chat = new ScriptedChatClient("{\"pairs\":[{\"index\":0,\"duplicated\":true,\"merged\":\"碳中和\"}]}");
        var cache = new MemoryCompileCache();
        var usage = Substitute.For<IAiUsageRecorder>();
        var judge = new KnowledgeGraphMergeJudge(Registry(), new StubProvider(chat),
            NullLoggerFactory.Instance, [cache], Options.Create(new AiRagOptions()), TimeProvider.System, usage);
        var pairs = new[] { new AiKnowledgeGraphMergePairInput("碳中和", "碳中和目标", "concept", "concept") };

        var first = await judge.JudgeAsync(pairs);
        var second = await judge.JudgeAsync(pairs);

        Assert.True(first.Succeeded);
        Assert.True(Assert.Single(first.Judgments).Duplicated);
        Assert.True(second.Succeeded);
        Assert.Equal(1, chat.CallCount);
        Assert.Equal("graph_merge", Assert.Single(cache.Entries.Values).Kind);
        await usage.Received(1).RecordAsync(Arg.Any<long>(), "chat", Arg.Any<string?>(), AiUsageScenes.Graph,
            Arg.Any<long>(), Arg.Any<int>(), Arg.Any<int>(), true, Arg.Any<CancellationToken>());

        var empty = await judge.JudgeAsync([]);
        Assert.True(empty.Succeeded);
        Assert.Equal(1, chat.CallCount);
    }

    [Fact]
    public async Task 图谱抽取成功写缓存命中复用而Note降级不写缓存()
    {
        var chat = new ScriptedChatClient("{\"entities\":[{\"name\":\"碳中和\",\"type\":\"other\",\"evidence_chunk_ids\":[101]}],\"relations\":[]}");
        var cache = new MemoryCompileCache();
        var usage = Substitute.For<IAiUsageRecorder>();
        var repository = Substitute.For<ISysAiModelRepository>();
        repository.GetDefaultAsync(AiModelTypes.Chat, Arg.Any<CancellationToken>()).Returns(new SysAiModel
        {
            Id = 1,
            ModelKey = "chat",
            ModelType = AiModelTypes.Chat,
            ModelName = "gpt-4o",
            BaseUrl = "https://example.invalid/v1",
            ApiKey = "sk-test",
            TimeoutSeconds = 30,
            MaxContextMessages = 20
        });
        var provider = Substitute.For<IAiChatClientProvider>();
        provider.GetClient(Arg.Any<AiModelDescriptor>()).Returns(chat);
        var extractor = new KnowledgeGraphEntityRelationExtractor(repository, provider,
            NullLogger<KnowledgeGraphEntityRelationExtractor>.Instance, [cache], Options.Create(new AiRagOptions()),
            TimeProvider.System, usage);
        var request = new AiKnowledgeEntityRelationRequest(7, "标题",
            [new AiKnowledgeExtractionChunk(101, 1, null, "碳中和正文")], 20, 20);

        var first = await extractor.ExtractAsync(request);
        var second = await extractor.ExtractAsync(request);

        Assert.Null(first.Note);
        Assert.Null(second.Note);
        Assert.Single(second.Entities);
        Assert.Equal(1, chat.CallCount);
        Assert.Equal("graph_extract", Assert.Single(cache.Entries.Values).Kind);
        await usage.Received(1).RecordAsync(7, "chat", Arg.Any<string?>(), AiUsageScenes.Graph,
            Arg.Any<long>(), Arg.Any<int>(), Arg.Any<int>(), true, Arg.Any<CancellationToken>());

        chat.Reply = "{\"entities\":[],\"relations\":[]}";
        var emptyResult = await extractor.ExtractAsync(request with { Title = "另一个标题" });
        Assert.NotNull(emptyResult.Note);
        Assert.Equal(1, cache.SetCalls);
    }

    [Fact]
    public async Task 缓存读写异常应降级为未命中并跳过写入不阻断主链()
    {
        var chat = new ScriptedChatClient("{\"summary\":\"容错摘要\"}");
        var cache = new MemoryCompileCache { ThrowOnGet = true, ThrowOnSet = true };
        var summarizer = CreateWiki(chat, cache, usageRecorder: null);

        var result = await summarizer.SummarizeAsync(new AiKnowledgeWikiRequest(7, "标题", "正文", null));

        Assert.Equal("容错摘要", result.Summary);
        Assert.Equal(1, chat.CallCount);
    }

    private static IAiModelRegistry Registry()
    {
        var registry = Substitute.For<IAiModelRegistry>();
        registry.ListEnabledAsync(Arg.Any<CancellationToken>()).Returns([Model]);
        return registry;
    }

    private static KnowledgeWikiSummarizer CreateWiki(ScriptedChatClient chat, IAiKnowledgeCompileCache cache,
        IAiUsageRecorder? usageRecorder)
        => new(Registry(), new StubProvider(chat), NullLoggerFactory.Instance, [cache],
            Options.Create(new AiRagOptions()), TimeProvider.System, usageRecorder);

    private sealed class MemoryCompileCache : IAiKnowledgeCompileCache
    {
        public Dictionary<string, AiKnowledgeCompileCacheEntry> Entries { get; } = new(StringComparer.Ordinal);

        public int GetCalls { get; private set; }

        public int SetCalls { get; private set; }

        public bool ThrowOnGet { get; set; }

        public bool ThrowOnSet { get; set; }

        public Task<string?> GetAsync(string cacheKey, CancellationToken ct = default)
        {
            GetCalls++;
            if (ThrowOnGet)
            {
                throw new InvalidOperationException("缓存库读取故障");
            }
            return Task.FromResult(Entries.TryGetValue(cacheKey, out var entry) && entry.ExpiresAtUtc > DateTime.UtcNow
                ? entry.ResponseJson : null);
        }

        public Task SetAsync(AiKnowledgeCompileCacheEntry entry, CancellationToken ct = default)
        {
            SetCalls++;
            if (ThrowOnSet)
            {
                throw new InvalidOperationException("缓存库写入故障");
            }
            Entries[entry.CacheKey] = entry;
            return Task.CompletedTask;
        }

        public Task<int> DeleteExpiredAsync(DateTime nowUtc, int batchSize, CancellationToken ct = default)
            => Task.FromResult(0);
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

        public async Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages,
            ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            CallCount++;
            await Task.Yield();
            return new ChatResponse(new ChatMessage(ChatRole.Assistant, Reply));
        }

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages, ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            CallCount++;
            await Task.Yield();
            yield return new ChatResponseUpdate(ChatRole.Assistant, Reply);
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
        }
    }
}
