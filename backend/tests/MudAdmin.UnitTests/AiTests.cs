using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json;

using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Caching;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Models;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Ai;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.UnitTests;

/// <summary>
/// AI 能力测试（docs §5.8，Microsoft Agent Framework）：ChatClientAgent 调用与回复、会话快照续接、
/// 消息限长、未启用/空消息报错，以及内置工具（AIFunction 与 MCP 共用）的输出。
/// 全部离线：用桩 IChatClient，不依赖真实模型。
/// </summary>
public class AiTests
{
    /// <summary>测试登录用户 ID（会话键按用户分区：ai:session:{userId}:{sessionId}）</summary>
    private const long TestUserId = 7;

    private sealed class FakeOptionsMonitor<T>(T value) : IOptionsMonitor<T>
    {
        public T CurrentValue { get; } = value;

        public T Get(string? name) => CurrentValue;

        public IDisposable? OnChange(Action<T, string?> listener) => null;
    }

    /// <summary>记录收到的消息（MAF 会把会话历史拼进来）并返回固定回复</summary>
    private sealed class RecordingChatClient : IChatClient
    {
        public List<IReadOnlyList<ChatMessage>> Calls { get; } = [];

        public List<string?> Instructions { get; } = [];

        /// <summary>流式调用收到的消息（Workflows 内部走流式）</summary>
        public List<IReadOnlyList<ChatMessage>> StreamCalls { get; } = [];

        /// <summary>每次调用挂载的工具数量（专家路由断言用）</summary>
        public List<int> ToolCounts { get; } = [];

        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            MaybeFail();
            var list = messages.ToList();
            Calls.Add(list);
            Instructions.Add(options?.Instructions);
            ToolCounts.Add(options?.Tools?.Count ?? 0);
            var reply = new ChatMessage(ChatRole.Assistant, Reply(options, list));
            return Task.FromResult(new ChatResponse(reply) { ModelId = "fake-model" });
        }

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages, ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            MaybeFail();
            Instructions.Add(options?.Instructions);
            ToolCounts.Add(options?.Tools?.Count ?? 0);
            StreamCalls.Add(messages.ToList());
            await Task.Yield();
            if (options?.Instructions?.Contains("提炼", StringComparison.Ordinal) == true)
            {
                yield return new ChatResponseUpdate(ChatRole.Assistant, "任务：提炼结果");
                yield break;
            }

            if (options?.Instructions?.Contains("回答问题", StringComparison.Ordinal) == true)
            {
                yield return new ChatResponseUpdate(ChatRole.Assistant, "最终回答");
                yield break;
            }

            yield return new ChatResponseUpdate(ChatRole.Assistant, "你好");

            // 已产出内容后上游断开：此时不得降级（避免"半句话换模型"）
            if (FailAfterFirstChunk)
            {
                throw new HttpRequestException("上游中途断开");
            }

            // B12：模拟客户端 abort（上游读到一半被取消）
            if (AbortAfterFirstChunk)
            {
                throw new OperationCanceledException("客户端断开");
            }

            yield return new ChatResponseUpdate(ChatRole.Assistant, "世界");
        }

        /// <summary>首个增量后抛取消：用于验证"流式中途断开仍保存会话快照"</summary>
        public bool AbortAfterFirstChunk { get; set; }

        /// <summary>还有多少次调用要在"产出任何内容之前"失败（降级链测试用；每次失败自减）</summary>
        public int FailuresRemaining { get; set; }

        /// <summary>首个增量后抛上游错误：验证"已产出内容不降级"</summary>
        public bool FailAfterFirstChunk { get; set; }

        private void MaybeFail()
        {
            if (FailuresRemaining <= 0)
            {
                return;
            }
            FailuresRemaining--;
            throw new HttpRequestException("上游 503 Service Unavailable");
        }

        private static string Reply(ChatOptions? options, IReadOnlyList<ChatMessage> messages)
            => options?.Instructions switch
            {
                var text when text?.Contains("提炼", StringComparison.Ordinal) == true => "任务：提炼结果",
                var text when text?.Contains("回答问题", StringComparison.Ordinal) == true => "最终回答",
                _ => "回复：" + messages[^1].Text
            };

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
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

    /// <summary>模型注册表桩：记录请求的 modelKey，便于断言前端选择被正确传递；可选降级模型</summary>
    private sealed class StubModelRegistry(AiModelDescriptor model) : IAiModelRegistry
    {
        public List<string?> RequestedKeys { get; } = [];

        /// <summary>降级目标（FindAsync 命中它时返回；未设置表示"降级模型已停用/删除"）</summary>
        public AiModelDescriptor? Fallback { get; set; }

        public Task<AiModelDescriptor> ResolveAsync(string? modelKey, CancellationToken ct = default)
        {
            RequestedKeys.Add(modelKey);
            return Task.FromResult(model);
        }

        public Task<AiModelDescriptor?> FindAsync(string? modelKey, CancellationToken ct = default)
        {
            var found = Fallback is not null && string.Equals(Fallback.ModelKey, modelKey, StringComparison.Ordinal)
                ? Fallback
                : string.Equals(model.ModelKey, modelKey, StringComparison.Ordinal)
                    ? model
                    : null;
            return Task.FromResult(found);
        }

        public Task<IReadOnlyList<AiModelDescriptor>> ListEnabledAsync(CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<AiModelDescriptor>>([model]);

        public void Invalidate()
        {
        }
    }

    /// <summary>用量仓储桩：记录每轮写入的行；<see cref="UsedToday"/> 模拟"今天已用次数"</summary>
    private sealed class FakeUsageStore : IAiUsageStore
    {
        public List<AiUsageEntry> Entries { get; } = [];

        public int UsedToday { get; set; }

        public Task RecordAsync(AiUsageEntry entry, CancellationToken ct = default)
        {
            Entries.Add(entry);
            return Task.CompletedTask;
        }

        public Task<int> CountTodayAsync(long userId, string modelKey, CancellationToken ct = default)
            => Task.FromResult(UsedToday);
    }

    private sealed class FakeCacheStore : ICacheStore
    {
        public Dictionary<string, object?> Values { get; } = [];

        public Task<T?> GetAsync<T>(string key, CancellationToken ct = default)
            => Task.FromResult(Values.TryGetValue(key, out var value) ? (T?)value : default);

        public Task<IReadOnlyDictionary<string, T>> GetManyAsync<T>(IReadOnlyCollection<string> keys,
            CancellationToken ct = default)
        {
            var result = new Dictionary<string, T>(StringComparer.Ordinal);
            foreach (var key in keys)
            {
                if (Values.TryGetValue(key, out var value) && value is T typed)
                {
                    result[key] = typed;
                }
            }
            return Task.FromResult<IReadOnlyDictionary<string, T>>(result);
        }

        public Task SetAsync<T>(string key, T value, TimeSpan? expiry = null, CancellationToken ct = default)
        {
            Values[key] = value;
            return Task.CompletedTask;
        }

        public Task SetManyAsync<T>(IReadOnlyDictionary<string, T> values, TimeSpan? expiry = null,
            CancellationToken ct = default)
        {
            foreach (var (key, value) in values)
            {
                Values[key] = value;
            }
            return Task.CompletedTask;
        }

        public Task<bool> SetIfNotExistsAsync<T>(string key, T value, TimeSpan? expiry = null,
            CancellationToken ct = default)
        {
            if (Values.ContainsKey(key))
            {
                return Task.FromResult(false);
            }
            Values[key] = value;
            return Task.FromResult(true);
        }

        public Task<bool> RemoveAsync(string key, CancellationToken ct = default)
            => Task.FromResult(Values.Remove(key));

        public Task RemoveByPatternAsync(string pattern, CancellationToken ct = default) => Task.CompletedTask;

        public Task<bool> ExistsAsync(string key, CancellationToken ct = default)
            => Task.FromResult(Values.ContainsKey(key));

        public Task<long> IncrementAsync(string key, TimeSpan? expiry = null, CancellationToken ct = default)
            => Task.FromResult(1L);

        public Task<T?> TakeAsync<T>(string key, CancellationToken ct = default)
            => Task.FromResult<T?>(default);

        public Task SetAddAsync(string key, string member, TimeSpan? expiry = null, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task SetRemoveAsync(string key, string member, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task<IReadOnlyList<string>> SetMembersAsync(string key, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<string>>([]);
    }

    /// <summary>外部 MCP 工具桩（单测不连接远端）</summary>
    private sealed class EmptyMcpToolSource : IMcpClientToolSource
    {
        public ValueTask<IReadOnlyList<AIFunction>> GetToolsAsync(CancellationToken ct = default)
            => ValueTask.FromResult<IReadOnlyList<AIFunction>>([]);
    }

    /// <summary>测试用模型描述（默认支持工具、无模型级指令、超时 60 秒、不限配额、无降级链）</summary>
    private static AiModelDescriptor Model(string? systemPrompt = null, bool supportsTools = true,
        int maxContextMessages = 0, string modelKey = "test-model", int dailyQuota = 0,
        string? fallbackModelKey = null)
        => new(1, modelKey, modelKey + "（测试）", "openai", "https://api.example.com/v1", modelKey, "sk-test",
            60, maxContextMessages, systemPrompt, supportsTools, true, fallbackModelKey, dailyQuota);

    /// <summary>取出 JSON 里全部字符串值（MAF 会把非 ASCII 转义成 \uXXXX，直接断言原文会误判）</summary>
    private static List<string> JsonStrings(string json)
        => Flatten(JsonDocument.Parse(json).RootElement).ToList();

    private static IEnumerable<string> Flatten(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.Object => element.EnumerateObject().SelectMany(property => Flatten(property.Value)),
        JsonValueKind.Array => element.EnumerateArray().SelectMany(Flatten),
        JsonValueKind.String => [element.GetString()!],
        _ => []
    };

    private static MafAiChatClient Client(RecordingChatClient chat, FakeCacheStore cache,
        bool enabled = true, int maxMessages = 20, bool multiAgent = false,
        bool specialistRouting = false, string systemPrompt = "你是MudAdmin 助手",
        AiModelDescriptor? model = null, StubModelRegistry? registry = null,
        FakeUsageStore? usageStore = null,
        params AIFunction[] functions)
        => new(registry ?? new StubModelRegistry(model ?? Model()), new StubProvider(chat), functions,
            new EmptyMcpToolSource(), cache, usageStore ?? new FakeUsageStore(),
            new StubCurrentUser(new LoginUser { UserId = TestUserId }),
            new FakeOptionsMonitor<AiOptions>(new AiOptions
            {
                Enabled = enabled,
                SystemPrompt = systemPrompt,
                MaxMessages = maxMessages,
                UseMultiAgent = multiAgent,
                UseSpecialistRouting = specialistRouting,
                OpsKeywords = ["时间", "服务器"],
                OpsPrompt = "运维专家",
                GeneralPrompt = "通用助手",
            }),
            NullLoggerFactory.Instance);

    private static AiChatRequest Request(string? sessionId = null, params string[] contents)
        => new(sessionId, contents.Select(text => new AiChatMessage("user", text)).ToList(), null);

    [Fact]
    public async Task 未启用时应明确报错()
    {
        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await Client(new RecordingChatClient(), new FakeCacheStore(), enabled: false)
                .ChatAsync(Request(null, "你好")));
        Assert.Contains("未启用", ex.Message);
    }

    [Fact]
    public async Task 空消息应拒绝()
    {
        var ex = await Assert.ThrowsAsync<DomainException>(async () =>
            await Client(new RecordingChatClient(), new FakeCacheStore())
                .ChatAsync(new AiChatRequest(null, [], null)));
        Assert.Contains("不能为空", ex.Message);
    }

    [Fact]
    public async Task 应返回Agent回复并生成会话id()
    {
        var chat = new RecordingChatClient();
        var reply = await Client(chat, new FakeCacheStore()).ChatAsync(Request(null, "你好"));

        Assert.Equal("回复：你好", reply.Content);
        Assert.Equal("test-model", reply.Model);
        Assert.Equal(32, reply.SessionId.Length);
        Assert.Single(chat.Calls);
    }

    [Fact]
    public async Task 会话快照应写入缓存并可续接()
    {
        var chat = new RecordingChatClient();
        var cache = new FakeCacheStore();
        var client = Client(chat, cache);

        var first = await client.ChatAsync(Request(null, "第一句"));
        Assert.True(cache.Values.ContainsKey(AiSessionKeys.Key(TestUserId, first.SessionId)));

        var cached = (string)cache.Values[AiSessionKeys.Key(TestUserId, first.SessionId)]!;
        Assert.Equal("test-model", JsonDocument.Parse(cached).RootElement.GetProperty("modelKey").GetString());
        Assert.Contains("第一句", JsonStrings(cached));

        await client.ChatAsync(Request(first.SessionId, "第二句"));

        // 第二次调用时 MAF 已把历史（第一句 + 助手回复）拼进消息
        var secondCall = chat.Calls[^1];
        Assert.Contains(secondCall, message => message.Text == "第一句");
        Assert.Contains(secondCall, message => message.Text == "回复：第一句");
    }

    [Fact]
    public async Task 会话快照损坏时应新建会话()
    {
        var chat = new RecordingChatClient();
        var cache = new FakeCacheStore();
        cache.Values[AiSessionKeys.Key(TestUserId, "broken")] = "{not-json";

        var reply = await Client(chat, cache).ChatAsync(Request("broken", "你好"));

        Assert.Equal("broken", reply.SessionId);
        Assert.Single(chat.Calls);
    }

    [Fact]
    public async Task 流式对话应逐帧下发并以done结束()
    {
        var chat = new RecordingChatClient();
        var cache = new FakeCacheStore();
        var client = Client(chat, cache);

        var chunks = new List<AiChatStreamChunk>();
        await foreach (var chunk in client.ChatStreamAsync(Request(null, "你好")))
        {
            chunks.Add(chunk);
        }

        Assert.Equal("你好世界", string.Concat(chunks.Where(chunk => !chunk.Done).Select(chunk => chunk.Delta)));
        var last = chunks[^1];
        Assert.True(last.Done);
        Assert.Equal(32, last.SessionId.Length);
        Assert.True(cache.Values.ContainsKey(AiSessionKeys.Key(TestUserId, last.SessionId)));
        Assert.Contains("你好", JsonStrings((string)cache.Values[AiSessionKeys.Key(TestUserId, last.SessionId)]!));
    }

    [Fact]
    public async Task 流式未启用时应在首个增量前报错()
    {
        var client = Client(new RecordingChatClient(), new FakeCacheStore(), enabled: false);

        await Assert.ThrowsAsync<ServiceException>(async () =>
        {
            await foreach (var _ in client.ChatStreamAsync(Request(null, "hi")))
            {
            }
        });
    }

    [Fact]
    public async Task 历史消息应按上限截断()
    {
        var chat = new RecordingChatClient();
        await Client(chat, new FakeCacheStore(), maxMessages: 2)
            .ChatAsync(Request(null, "m1", "m2", "m3", "m4"));

        var messages = chat.Calls[0];
        Assert.DoesNotContain(messages, message => message.Text == "m1");
        Assert.DoesNotContain(messages, message => message.Text == "m2");
        Assert.Equal("m3", messages[^2].Text);
        Assert.Equal("m4", messages[^1].Text);
    }

    [Fact]
    public async Task 多智能体模式应按规划再回答且只返回最终文本()
    {
        var chat = new RecordingChatClient();
        var client = Client(chat, new FakeCacheStore(), multiAgent: true, systemPrompt: "你负责回答问题。");

        var reply = await client.ChatAsync(Request(null, "查一下服务器时间"));

        Assert.Equal("最终回答", reply.Content);
        Assert.Equal(2, chat.Instructions.Count);
        Assert.Contains("提炼", chat.Instructions[0]);
        Assert.Contains("回答问题", chat.Instructions[1]);
        // 回答 Agent 收到的输入是规划结果（Workflows 内部以流式驱动各 Agent）
        Assert.Contains(chat.StreamCalls[1], message => message.Text!.Contains("任务："));
    }

    [Fact]
    public async Task 多智能体流式应只下发最终回答的增量()
    {
        var chat = new RecordingChatClient();
        var client = Client(chat, new FakeCacheStore(), multiAgent: true, systemPrompt: "你负责回答问题。");

        var chunks = new List<AiChatStreamChunk>();
        await foreach (var chunk in client.ChatStreamAsync(Request(null, "查一下服务器时间")))
        {
            chunks.Add(chunk);
        }

        var text = string.Concat(chunks.Where(chunk => !chunk.Done).Select(chunk => chunk.Delta));
        Assert.Contains("最终回答", text);
        // 规划 Agent 的增量不应下发（AgentId 可识别时过滤；不可识别时退化为全量，见实现注释）
        Assert.DoesNotContain("任务：提炼结果", text);
    }

    [Fact]
    public async Task 专家路由_运维问题应挂工具并使用运维指令()
    {
        var chat = new RecordingChatClient();
        var tool = AIFunctionFactory.Create((Func<string>)(() => "ok"), "get_server_time", "服务端时间");
        var client = Client(chat, new FakeCacheStore(), specialistRouting: true, functions: tool);

        await client.ChatAsync(Request(null, "服务器现在几点"));

        Assert.Equal("运维专家", chat.Instructions[0]);
        Assert.Equal(1, chat.ToolCounts[0]);
    }

    [Fact]
    public async Task 专家路由_闲聊不应挂工具()
    {
        var chat = new RecordingChatClient();
        var tool = AIFunctionFactory.Create((Func<string>)(() => "ok"), "get_server_time", "服务端时间");
        var client = Client(chat, new FakeCacheStore(), specialistRouting: true, functions: tool);

        await client.ChatAsync(Request(null, "讲个笑话"));

        Assert.Equal("通用助手", chat.Instructions[0]);
        Assert.Equal(0, chat.ToolCounts[0]);
    }

    [Fact]
    public async Task 专家路由关闭时应使用全局指令与全量工具()
    {
        var chat = new RecordingChatClient();
        var tool = AIFunctionFactory.Create((Func<string>)(() => "ok"), "get_server_time", "服务端时间");
        var client = Client(chat, new FakeCacheStore(), functions: tool);

        await client.ChatAsync(Request(null, "服务器现在几点"));

        Assert.Equal("你是MudAdmin 助手", chat.Instructions[0]);
        Assert.Equal(1, chat.ToolCounts[0]);
    }

    [Theory]
    [InlineData("服务器现在几点", "ops")]
    [InlineData("帮我查下系统日志", "ops")]
    [InlineData("讲个笑话", "general")]
    [InlineData("", "general")]
    public void 路由应按关键词判定意图(string text, string expected)
    {
        var settings = new AiOptions { OpsKeywords = ["服务器", "系统"] };
        Assert.Equal(expected, SpecialistRouter.Route(text, settings));
    }

    [Fact]
    public async Task 工具应作为AIFunction注册并可被调用()
    {
        var function = AIFunctionFactory.Create((Func<string>)(() => "tool-result"), "get_current_user",
            "获取当前用户");
        var chat = new RecordingChatClient();

        await Client(chat, new FakeCacheStore(), functions: function).ChatAsync(Request(null, "hi"));

        Assert.Equal("get_current_user", function.Name);
        Assert.Equal("tool-result", (await function.InvokeAsync())?.ToString());
    }

    [Fact]
    public void 工具服务应输出当前用户与服务端时间()
    {
        var currentUser = new StubCurrentUser(new LoginUser
        {
            UserId = 7,
            Username = "admin",
            Nickname = "MudAdmin",
            DeptId = 100,
        });
        var service = new AiToolService(currentUser, TimeProvider.System);

        var userJson = JsonDocument.Parse(service.GetCurrentUserJson()).RootElement;
        Assert.Equal(7, userJson.GetProperty("userId").GetInt64());
        Assert.Equal("admin", userJson.GetProperty("username").GetString());

        var timeJson = JsonDocument.Parse(service.GetServerTimeJson()).RootElement;
        Assert.False(string.IsNullOrWhiteSpace(timeJson.GetProperty("iso").GetString()));
    }

    [Fact]
    public void 未登录时工具应返回提示而非抛异常()
    {
        var service = new AiToolService(new StubCurrentUser(null), TimeProvider.System);
        var json = JsonDocument.Parse(service.GetCurrentUserJson()).RootElement;
        Assert.Contains("未绑定登录用户", json.GetProperty("message").GetString());
    }

    [Theory]
    [InlineData("abc", true)]
    [InlineData("2f8a1c4d9e0b4d6fa1c2d3e4f5a6b7c8", true)]
    [InlineData("", false)]
    [InlineData(" ", false)]
    [InlineData("1:other", false)]
    public void 会话标识合法性应与删除端点同口径(string sessionId, bool expected)
        => Assert.Equal(expected, AiSessionKeys.IsValid(sessionId));

    [Fact]
    public async Task 非法会话标识应拒绝续聊()
    {
        var ex = await Assert.ThrowsAsync<DomainException>(async () =>
            await Client(new RecordingChatClient(), new FakeCacheStore())
                .ChatAsync(Request("7:someone-else", "你好")));
        Assert.Contains("不合法", ex.Message);
    }

    [Fact]
    public async Task 删除会话只能命中当前用户命名空间()
    {
        var cache = new FakeCacheStore();
        cache.Values[AiSessionKeys.Key(TestUserId, "s1")] = "{}";
        // 他人的同名会话（仅 userId 不同）
        cache.Values[AiSessionKeys.Key(TestUserId + 1, "s1")] = "{}";

        var store = new AiSessionStore(cache, new StubCurrentUser(new LoginUser { UserId = TestUserId }));

        Assert.True(await store.DeleteAsync("s1"));
        Assert.False(cache.Values.ContainsKey(AiSessionKeys.Key(TestUserId, "s1")));
        Assert.True(cache.Values.ContainsKey(AiSessionKeys.Key(TestUserId + 1, "s1")));
    }

    [Fact]
    public async Task 未登录或非法标识时删除会话应返回false()
    {
        var cache = new FakeCacheStore();
        var anonymous = new AiSessionStore(cache, new StubCurrentUser(null));

        Assert.False(await anonymous.DeleteAsync("s1"));
        Assert.False(await anonymous.DeleteAsync("7:s1"));
        Assert.False(await anonymous.DeleteAsync(new string('a', AiSessionKeys.MaxSessionIdLength + 1)));
    }

    [Fact]
    public async Task 应把请求的模型标识传给注册表()
    {
        var registry = new StubModelRegistry(Model());
        await Client(new RecordingChatClient(), new FakeCacheStore(), registry: registry)
            .ChatAsync(new AiChatRequest(null, [new AiChatMessage("user", "你好")], "qwen-plus"));

        Assert.Equal("qwen-plus", registry.RequestedKeys[^1]);
    }

    [Fact]
    public async Task 模型不支持工具时不应挂载任何工具()
    {
        var chat = new RecordingChatClient();
        var tool = AIFunctionFactory.Create((Func<string>)(() => "ok"), "get_server_time", "服务端时间");

        await Client(chat, new FakeCacheStore(), model: Model(supportsTools: false), functions: tool)
            .ChatAsync(Request(null, "服务器现在几点"));

        Assert.Equal(0, chat.ToolCounts[0]);
    }

    [Fact]
    public async Task 模型级指令应优先于全局指令()
    {
        var chat = new RecordingChatClient();

        await Client(chat, new FakeCacheStore(), model: Model(systemPrompt: "模型级指令"))
            .ChatAsync(Request(null, "你好"));

        Assert.Equal("模型级指令", chat.Instructions[0]);
    }

    [Fact]
    public async Task 模型级上下文上限应收敛全局上限()
    {
        var chat = new RecordingChatClient();

        await Client(chat, new FakeCacheStore(), maxMessages: 20, model: Model(maxContextMessages: 2))
            .ChatAsync(Request(null, "m1", "m2", "m3", "m4"));

        var messages = chat.Calls[0];
        Assert.Equal(2, messages.Count);
        Assert.Equal("m3", messages[0].Text);
        Assert.Equal("m4", messages[1].Text);
    }

    [Fact]
    public async Task 会话快照应带模型绑定且模型不一致时重建会话()
    {
        var chatA = new RecordingChatClient();
        var cache = new FakeCacheStore();
        var clientA = Client(chatA, cache, model: Model() with { ModelKey = "model-a" });

        var first = await clientA.ChatAsync(Request(null, "第一句"));
        var cached = (string)cache.Values[AiSessionKeys.Key(TestUserId, first.SessionId)]!;
        Assert.Contains("model-a", cached);
        Assert.Contains("state", cached);

        // 换模型续聊同一个 sessionId：不得复用旧上下文
        var chatB = new RecordingChatClient();
        var clientB = Client(chatB, cache, model: Model() with { ModelKey = "model-b" });
        await clientB.ChatAsync(Request(first.SessionId, "第二句"));

        var messages = chatB.Calls[0];
        Assert.DoesNotContain(messages, message => message.Text == "第一句");
        Assert.Equal("第二句", messages[^1].Text);
    }

    [Fact]
    public async Task 流式中途断开也应保存会话快照()
    {
        var chat = new RecordingChatClient { AbortAfterFirstChunk = true };
        var cache = new FakeCacheStore();
        var client = Client(chat, cache);

        string? sessionId = null;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await foreach (var chunk in client.ChatStreamAsync(Request(null, "你好")))
            {
                sessionId = chunk.SessionId;
            }
        });

        Assert.NotNull(sessionId);
        Assert.True(cache.Values.ContainsKey(AiSessionKeys.Key(TestUserId, sessionId!)));
    }

    // ── P3：用量归因 · 每日配额 · 单层降级 ──────────────────

    [Fact]
    public async Task 非流式成功应写入一条用量记录()
    {
        var usage = new FakeUsageStore();

        await Client(new RecordingChatClient(), new FakeCacheStore(), usageStore: usage)
            .ChatAsync(Request(null, "你好"));

        var entry = Assert.Single(usage.Entries);
        Assert.True(entry.Success);
        Assert.False(entry.Stream);
        Assert.Equal(TestUserId, entry.UserId);
        Assert.Equal("test-model", entry.ModelKey);
        Assert.Equal("test-model", entry.ModelName);
        Assert.Null(entry.DegradedFrom);
        Assert.False(string.IsNullOrWhiteSpace(entry.SessionId));
    }

    [Fact]
    public async Task 流式成功应写入一条流式用量记录()
    {
        var usage = new FakeUsageStore();

        await foreach (var _ in Client(new RecordingChatClient(), new FakeCacheStore(), usageStore: usage)
                           .ChatStreamAsync(Request(null, "你好")))
        {
        }

        var entry = Assert.Single(usage.Entries);
        Assert.True(entry.Success);
        Assert.True(entry.Stream);
    }

    [Fact]
    public async Task 上游失败且无降级时应写入失败用量并原样抛出()
    {
        var chat = new RecordingChatClient { FailuresRemaining = 1 };
        var usage = new FakeUsageStore();

        await Assert.ThrowsAsync<HttpRequestException>(async () =>
            await Client(chat, new FakeCacheStore(), usageStore: usage).ChatAsync(Request(null, "你好")));

        var entry = Assert.Single(usage.Entries);
        Assert.False(entry.Success);
        Assert.Equal(0, entry.InputTokens + entry.OutputTokens);
    }

    [Fact]
    public async Task 配额超限应拒绝且不产生用量行()
    {
        var chat = new RecordingChatClient();
        var usage = new FakeUsageStore { UsedToday = 3 };

        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await Client(chat, new FakeCacheStore(), model: Model(dailyQuota: 3), usageStore: usage)
                .ChatAsync(Request(null, "你好")));

        Assert.Contains("上限", ex.Message);
        Assert.Empty(chat.Calls);
        // 配额拒绝不算一次"已触达模型"的调用：否则拒绝会持续累加，用户当天被永久锁死
        Assert.Empty(usage.Entries);
    }

    [Fact]
    public async Task 配额未超限应放行()
    {
        var chat = new RecordingChatClient();
        var usage = new FakeUsageStore { UsedToday = 2 };

        await Client(chat, new FakeCacheStore(), model: Model(dailyQuota: 3), usageStore: usage)
            .ChatAsync(Request(null, "你好"));

        Assert.Single(chat.Calls);
    }

    [Fact]
    public async Task 非流式首字节前失败应单层降级并标记来源()
    {
        var chat = new RecordingChatClient { FailuresRemaining = 1 };
        var usage = new FakeUsageStore();
        var registry = new StubModelRegistry(Model(fallbackModelKey: "backup"))
        {
            Fallback = Model(modelKey: "backup")
        };

        var reply = await Client(chat, new FakeCacheStore(), registry: registry, usageStore: usage)
            .ChatAsync(Request(null, "你好"));

        Assert.Equal("test-model", reply.DegradedFrom);
        Assert.Equal("backup", reply.ModelKey);
        // 只有一次成功调用写用量：modelKey 为实际服务模型，degradedFrom 指向主模型
        var entry = Assert.Single(usage.Entries);
        Assert.True(entry.Success);
        Assert.Equal("backup", entry.ModelKey);
        Assert.Equal("test-model", entry.DegradedFrom);
    }

    [Fact]
    public async Task 降级模型不可用时应直接抛出原异常()
    {
        var chat = new RecordingChatClient { FailuresRemaining = 1 };
        // 配置了降级链，但目标已停用/删除（FindAsync 返回 null）
        var registry = new StubModelRegistry(Model(fallbackModelKey: "gone"));

        await Assert.ThrowsAsync<HttpRequestException>(async () =>
            await Client(chat, new FakeCacheStore(), registry: registry).ChatAsync(Request(null, "你好")));
    }

    [Fact]
    public async Task 流式首帧前失败应降级并下发降级标记()
    {
        var chat = new RecordingChatClient { FailuresRemaining = 1 };
        var registry = new StubModelRegistry(Model(fallbackModelKey: "backup"))
        {
            Fallback = Model(modelKey: "backup")
        };

        var chunks = new List<AiChatStreamChunk>();
        await foreach (var chunk in Client(chat, new FakeCacheStore(), registry: registry).ChatStreamAsync(
                           Request(null, "你好")))
        {
            chunks.Add(chunk);
        }

        Assert.NotEmpty(chunks);
        Assert.All(chunks, chunk =>
        {
            Assert.Equal("backup", chunk.ModelKey);
            Assert.Equal("test-model", chunk.DegradedFrom);
        });
        Assert.Contains(chunks, chunk => chunk.Delta == "你好");
        Assert.True(chunks[^1].Done);
    }

    [Fact]
    public async Task 流式已产出内容后失败不得降级()
    {
        var chat = new RecordingChatClient { FailAfterFirstChunk = true };
        var registry = new StubModelRegistry(Model(fallbackModelKey: "backup"))
        {
            Fallback = Model(modelKey: "backup")
        };

        var received = new List<AiChatStreamChunk>();
        await Assert.ThrowsAsync<HttpRequestException>(async () =>
        {
            await foreach (var chunk in Client(chat, new FakeCacheStore(), registry: registry).ChatStreamAsync(
                               Request(null, "你好")))
            {
                received.Add(chunk);
            }
        });

        Assert.Single(received);             // 已下发的增量保留
        Assert.Single(chat.StreamCalls);     // 没有重投到降级模型
    }

    private sealed class StubCurrentUser(LoginUser? loginUser) : ICurrentUser
    {
        public LoginUser? LoginUser { get; } = loginUser;
    }
}
