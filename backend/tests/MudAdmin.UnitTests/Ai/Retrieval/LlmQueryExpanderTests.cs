using System.Runtime.CompilerServices;

using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using MudAdmin.AI;
using MudAdmin.AI.Retrieval;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.SharedKernel.Options;

using MudAdmin.AI.Models;
namespace MudAdmin.UnitTests.Ai.Retrieval;

/// <summary>
/// Multi-Query 扩展测试：<see cref="LlmQueryExpander"/>。
/// <para>
/// 断言：① 默认开关关闭时不调 LLM；② 解析会去掉编号/符号/引号、去重并排除原查询、按上限封顶；
/// ③ 超时 / 异常 / 空输出一律降级为"不扩展"且不抛出；调用方取消随主流程终止。
/// </para>
/// </summary>
public sealed class LlmQueryExpanderTests
{
    private static readonly AiModelDescriptor Model = new(
        1, "chat", "对话模型", "openai", "https://example.invalid/v1", "gpt-4o", "sk-test",
        30, 20, null, true, true);

    [Fact]
    public async Task 开关开启时应返回去重后的变体()
    {
        var chat = new ScriptedChatClient("1. Acme 分页插件用法\n2、Acme 分页怎么配置\n- Acme 分页插件用法");
        var expander = Create(chat, new AiRagOptions { QueryExpandEnabled = true, QueryExpandMaxVariants = 3 });

        var result = await expander.ExpandAsync(new QueryExpandRequest(Model, "Acme 分页", 3));

        Assert.True(result.Expanded);
        // 第三行与第一行重复（去编号后相同），应被去重。
        Assert.Equal(["Acme 分页插件用法", "Acme 分页怎么配置"], result.Queries);
        Assert.Equal(1, chat.CallCount);
        Assert.Contains("<用户问题>", chat.LastUserText!, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 开关默认关闭时不应调用模型()
    {
        var chat = new ScriptedChatClient("不应被调用");
        var expander = Create(chat);

        var result = await expander.ExpandAsync(new QueryExpandRequest(Model, "Acme 分页", 3));

        Assert.False(result.Expanded);
        Assert.Equal("disabled", result.Reason);
        Assert.Empty(result.Queries);
        Assert.Equal(0, chat.CallCount);
    }

    [Fact]
    public async Task 空查询应直接返回而不调用模型()
    {
        var chat = new ScriptedChatClient("不应被调用");
        var expander = Create(chat, new AiRagOptions { QueryExpandEnabled = true });

        var result = await expander.ExpandAsync(new QueryExpandRequest(Model, "  ", 3));

        Assert.False(result.Expanded);
        Assert.Equal("empty_query", result.Reason);
        Assert.Equal(0, chat.CallCount);
    }

    [Fact]
    public async Task 模型返回空输出时应降级为不扩展()
    {
        var chat = new ScriptedChatClient("\n  \n");
        var expander = Create(chat, new AiRagOptions { QueryExpandEnabled = true });

        var result = await expander.ExpandAsync(new QueryExpandRequest(Model, "Acme 分页", 3));

        Assert.False(result.Expanded);
        Assert.Equal("empty_output", result.Reason);
        Assert.Empty(result.Queries);
    }

    [Fact]
    public async Task 模型抛异常时应降级为不扩展而不抛出()
    {
        var chat = new ScriptedChatClient("unused") { FailWith = new HttpRequestException("上游 503") };
        var expander = Create(chat, new AiRagOptions { QueryExpandEnabled = true });

        var result = await expander.ExpandAsync(new QueryExpandRequest(Model, "Acme 分页", 3));

        Assert.False(result.Expanded);
        Assert.Equal("error", result.Reason);
    }

    [Fact]
    public async Task 独立超时应降级为不扩展()
    {
        var chat = new ScriptedChatClient("unused") { Delay = TimeSpan.FromSeconds(30) };
        var expander = Create(chat,
            new AiRagOptions { QueryExpandEnabled = true, QueryExpandTimeoutSeconds = 1 });

        var result = await expander.ExpandAsync(new QueryExpandRequest(Model, "Acme 分页", 3));

        Assert.False(result.Expanded);
        Assert.Equal("timeout", result.Reason);
    }

    [Fact]
    public async Task 调用方取消时应随主流程终止而不是降级()
    {
        var chat = new ScriptedChatClient("unused") { Delay = TimeSpan.FromSeconds(30) };
        var expander = Create(chat, new AiRagOptions { QueryExpandEnabled = true });
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            expander.ExpandAsync(new QueryExpandRequest(Model, "Acme 分页", 3), cts.Token));
    }

    [Fact]
    public void 解析应排除原查询并按上限封顶()
    {
        var parsed = LlmQueryExpander.Parse("Acme 分页\n变体一\n变体二\n变体三", "Acme 分页", 2);

        Assert.Equal(["变体一", "变体二"], parsed);
    }

    [Fact]
    public void 解析应去掉行首编号符号与引号()
    {
        var parsed = LlmQueryExpander.Parse("1) \"变体一\"\n* 变体二\n• 变体三", "原查询", 5);

        Assert.Equal(["变体一", "变体二", "变体三"], parsed);
    }

    [Fact]
    public void 解析应丢弃过短行并截断超长行()
    {
        var long1 = new string('长', LlmQueryExpander.MaxVariantChars + 50);
        var parsed = LlmQueryExpander.Parse($"a\n{long1}", "原查询", 5);

        Assert.Equal(LlmQueryExpander.MaxVariantChars, Assert.Single(parsed).Length);
    }

    private static LlmQueryExpander Create(ScriptedChatClient chat, AiRagOptions? options = null)
        => new(new StubProvider(chat), Options.Create(options ?? new AiRagOptions()), NullLoggerFactory.Instance);

    private sealed class StubProvider(IChatClient client) : IAiChatClientProvider
    {
        public IChatClient GetClient(AiModelDescriptor model) => client;

        public IChatClient CreateTransient(AiModelDescriptor model) => client;

        public void Release(string modelKey)
        {
        }
    }

    /// <summary>按脚本返回单条回复的 IChatClient（可注入延迟与异常；非流式与流式两条路径行为一致）。</summary>
    private sealed class ScriptedChatClient(string reply) : IChatClient
    {
        public int CallCount { get; private set; }

        public string? LastUserText { get; private set; }

        public Exception? FailWith { get; init; }

        public TimeSpan Delay { get; init; } = TimeSpan.Zero;

        public async Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages,
            ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            await PrepareAsync(messages, cancellationToken);
            return new ChatResponse(new ChatMessage(ChatRole.Assistant, reply));
        }

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages, ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await PrepareAsync(messages, cancellationToken);
            yield return new ChatResponseUpdate(ChatRole.Assistant, reply);
        }

        private async Task PrepareAsync(IEnumerable<ChatMessage> messages, CancellationToken cancellationToken)
        {
            CallCount++;
            LastUserText = messages.LastOrDefault()?.Text;
            if (Delay > TimeSpan.Zero)
            {
                await Task.Delay(Delay, cancellationToken);
            }

            cancellationToken.ThrowIfCancellationRequested();
            if (FailWith is not null)
            {
                throw FailWith;
            }
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
        }
    }
}
