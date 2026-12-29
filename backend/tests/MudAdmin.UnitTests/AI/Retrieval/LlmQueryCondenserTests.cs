using System.Runtime.CompilerServices;

using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using MudAdmin.AI;
using MudAdmin.AI.Retrieval;
using MudAdmin.Application.AI.Ports;
using MudAdmin.SharedKernel.Options;

using MudAdmin.AI.Models;
namespace MudAdmin.UnitTests.AI.Retrieval;

/// <summary>
/// 多轮查询改写测试：<see cref="LlmQueryCondenser"/>。
/// <para>
/// 断言三条硬语义：① 该跳过的场景<b>一次 LLM 都不调</b>（成本控制）；② 改写结果进入检索问题；
/// ③ 超时 / 异常 / 空输出 / 拒答一律降级为原问题且<b>绝不抛出</b>；只有调用方自身取消才随主流程终止。
/// </para>
/// </summary>
public sealed class LlmQueryCondenserTests
{
    private static readonly AiModelDescriptor Model = new(
        1, "chat", "对话模型", "openai", "https://example.invalid/v1", "gpt-4o", "sk-test",
        30, 20, null, true, true);

    private static readonly ConversationTurn[] History =
    [
        new("user", "Acme 的分页插件怎么用？"),
        new("assistant", "用 PageHelper.startPage 即可。"),
        new("user", "那它支持多表吗？")
    ];

    [Fact]
    public async Task 追问含指代词时应改写为自包含查询()
    {
        var chat = new ScriptedChatClient("Acme 分页插件是否支持多表查询");
        var condenser = Create(chat);

        var result = await condenser.CondenseAsync(new QueryCondenseRequest(Model, "那它支持多表吗？", History, 200));

        Assert.True(result.Condensed);
        Assert.Equal("Acme 分页插件是否支持多表查询", result.Query);
        Assert.Null(result.Reason);
        Assert.Equal(1, chat.CallCount);
        // 提示词必须把历史与本轮问题都包进数据围栏，避免历史里的指令被当成系统指令执行。
        var prompt = chat.LastUserText!;
        Assert.Contains("<对话历史>", prompt, StringComparison.Ordinal);
        Assert.Contains("Acme 的分页插件怎么用？", prompt, StringComparison.Ordinal);
        Assert.Contains("<本轮问题>", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 历史为空时不应调用模型()
    {
        var chat = new ScriptedChatClient("不应被调用");
        var condenser = Create(chat);

        var result = await condenser.CondenseAsync(new QueryCondenseRequest(Model, "它多少钱？", [], 200));

        Assert.False(result.Condensed);
        Assert.Equal("no_history", result.Reason);
        Assert.Equal("它多少钱？", result.Query);
        Assert.Equal(0, chat.CallCount);
    }

    [Fact]
    public async Task 历史里没有用户轮次时不应调用模型()
    {
        var chat = new ScriptedChatClient("不应被调用");
        var condenser = Create(chat);

        var result = await condenser.CondenseAsync(new QueryCondenseRequest(Model, "它多少钱？",
            [new ConversationTurn("assistant", "只有助手发言")], 200));

        Assert.False(result.Condensed);
        Assert.Equal("no_user_turn", result.Reason);
        Assert.Equal(0, chat.CallCount);
    }

    [Fact]
    public async Task 长问题且无指代词时视为自包含不应调用模型()
    {
        var chat = new ScriptedChatClient("不应被调用");
        var condenser = Create(chat);
        var question = new string('详', LlmQueryCondenser.SelfContainedChars + 10);

        var result = await condenser.CondenseAsync(new QueryCondenseRequest(Model, question, History, 200));

        Assert.False(result.Condensed);
        Assert.Equal("self_contained", result.Reason);
        Assert.Equal(question, result.Query);
        Assert.Equal(0, chat.CallCount);
    }

    [Fact]
    public async Task 开关关闭时不应调用模型()
    {
        var chat = new ScriptedChatClient("不应被调用");
        var condenser = Create(chat, new AiRagOptions { QueryCondenseEnabled = false });

        var result = await condenser.CondenseAsync(new QueryCondenseRequest(Model, "它多少钱？", History, 200));

        Assert.False(result.Condensed);
        Assert.Equal("disabled", result.Reason);
        Assert.Equal(0, chat.CallCount);
    }

    [Fact]
    public async Task 空问题应直接返回而不调用模型()
    {
        var chat = new ScriptedChatClient("不应被调用");
        var condenser = Create(chat);

        var result = await condenser.CondenseAsync(new QueryCondenseRequest(Model, "   ", History, 200));

        Assert.False(result.Condensed);
        Assert.Equal("empty_question", result.Reason);
        Assert.Equal(0, chat.CallCount);
    }

    [Fact]
    public async Task 模型返回空输出时应降级为原问题()
    {
        var chat = new ScriptedChatClient("   ");
        var condenser = Create(chat);

        var result = await condenser.CondenseAsync(new QueryCondenseRequest(Model, "它多少钱？", History, 200));

        Assert.False(result.Condensed);
        Assert.Equal("empty_output", result.Reason);
        Assert.Equal("它多少钱？", result.Query);
    }

    [Fact]
    public async Task 模型抛异常时应降级为原问题而不抛出()
    {
        var chat = new ScriptedChatClient("unused") { FailWith = new HttpRequestException("上游 503") };
        var condenser = Create(chat);

        var result = await condenser.CondenseAsync(new QueryCondenseRequest(Model, "它多少钱？", History, 200));

        Assert.False(result.Condensed);
        Assert.Equal("error", result.Reason);
        Assert.Equal("它多少钱？", result.Query);
    }

    [Fact]
    public async Task 独立超时应降级为原问题()
    {
        var chat = new ScriptedChatClient("unused") { Delay = TimeSpan.FromSeconds(30) };
        var condenser = Create(chat, new AiRagOptions { QueryCondenseTimeoutSeconds = 1 });

        var result = await condenser.CondenseAsync(new QueryCondenseRequest(Model, "它多少钱？", History, 200));

        Assert.False(result.Condensed);
        Assert.Equal("timeout", result.Reason);
        Assert.Equal("它多少钱？", result.Query);
    }

    [Fact]
    public async Task 槽位读取耗时与输出上限约束不应触发误超时()
    {
        var chat = new ScriptedChatClient("Acme 分页插件是否支持多表查询");
        var slot = new StubSlotProvider(TimeSpan.FromSeconds(1.5));
        var condenser = new LlmQueryCondenser(new StubProvider(chat),
            Options.Create(new AiRagOptions { QueryCondenseTimeoutSeconds = 1 }),
            NullLoggerFactory.Instance, slot);

        var result = await condenser.CondenseAsync(new QueryCondenseRequest(Model, "那它支持多表吗？", History, 200));

        Assert.True(result.Condensed);
        Assert.Equal(30, new AiRagOptions().QueryCondenseTimeoutSeconds);
        Assert.NotNull(chat.LastOptions);
        Assert.Equal(0f, chat.LastOptions!.Temperature);
        Assert.Equal(400, chat.LastOptions.MaxOutputTokens);
    }

    [Fact]
    public async Task 调用方取消时应随主流程终止而不是降级()
    {
        var chat = new ScriptedChatClient("unused") { Delay = TimeSpan.FromSeconds(30) };
        var condenser = Create(chat);
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            condenser.CondenseAsync(new QueryCondenseRequest(Model, "它多少钱？", History, 200), cts.Token));
    }

    [Theory]
    [InlineData("那它支持多表吗？", true)]
    [InlineData("这个怎么配", true)]
    [InlineData("How do I use it?", true)]
    [InlineData("with this in mind", true)]
    [InlineData("within the limit", false)]
    [InlineData("Acme 分页插件的用法", false)]
    public void 指代词判定应按词边界匹配(string question, bool expected)
        => Assert.Equal(expected, LlmQueryCondenser.ContainsReference(question));

    [Theory]
    [InlineData("\"改写结果\"", "改写结果")]
    [InlineData("“改写结果”", "改写结果")]
    [InlineData("  改写\n结果  ", "改写 结果")]
    public void 输出清洗应去掉包裹引号并压成单行(string raw, string expected)
        => Assert.Equal(expected, LlmQueryCondenser.Clean(raw, 200));

    [Fact]
    public void 输出清洗应按上限截断()
        => Assert.Equal(20, LlmQueryCondenser.Clean(new string('字', 100), 20).Length);

    private static LlmQueryCondenser Create(ScriptedChatClient chat, AiRagOptions? options = null)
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

        public ChatOptions? LastOptions { get; private set; }

        public Exception? FailWith { get; init; }

        public TimeSpan Delay { get; init; } = TimeSpan.Zero;

        public async Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages,
            ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            LastOptions = options;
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

    private sealed class StubSlotProvider(TimeSpan delay) : IAiPromptSlotProvider
    {
        public async Task<string?> ResolveAsync(string slotKey, CancellationToken ct = default)
        {
            await Task.Delay(delay, ct);
            return null;
        }
    }
}
