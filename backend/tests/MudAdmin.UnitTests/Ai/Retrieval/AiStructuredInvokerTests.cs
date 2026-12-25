using System.Runtime.CompilerServices;

using Microsoft.Extensions.AI;

using MudAdmin.AI.Retrieval;

namespace MudAdmin.UnitTests.Ai.Retrieval;

/// <summary>
/// 结构化调用统一口径测试：首轮可用不重试、推理型空输出改关闭推理并抬升预算、
/// 非推理型截断只抬升预算（不发上游不支持的参数）、用量按轮次累计。
/// </summary>
public sealed class AiStructuredInvokerTests
{
    [Fact]
    public async Task 首轮满足契约_只调用一次()
    {
        var client = new ScriptedClient([Response("{\"ok\":true}", reasoning: 10, output: 12)]);

        var result = await AiStructuredInvoker.InvokeAsync(client, Prompt(), 1_000,
            static text => !string.IsNullOrWhiteSpace(text) && text.Contains("\"ok\"", StringComparison.Ordinal));

        Assert.Equal(1, client.CallCount);
        Assert.Equal(1, result.Attempts);
        Assert.False(result.ReasoningDisabled);
        Assert.Null(client.Options[0]!.Reasoning);
        Assert.Equal(1_000, client.Options[0]!.MaxOutputTokens);
        Assert.Equal(12, result.OutputTokens);
    }

    [Fact]
    public async Task 推理型空输出_重试时关闭推理并抬升预算()
    {
        var client = new ScriptedClient(
        [
            Response(string.Empty, reasoning: 2_500, output: 2_500),
            Response("{\"ok\":true}", reasoning: 0, output: 40)
        ]);

        var result = await AiStructuredInvoker.InvokeAsync(client, Prompt(), 2_500,
            static text => !string.IsNullOrWhiteSpace(text));

        Assert.Equal(2, client.CallCount);
        Assert.Equal(2, result.Attempts);
        Assert.True(result.ReasoningDisabled);
        Assert.Null(client.Options[0]!.Reasoning);
        Assert.Equal(ReasoningEffort.None, client.Options[1]!.Reasoning!.Effort);
        Assert.Equal(8_000, client.Options[1]!.MaxOutputTokens);
        Assert.Equal(2_540, result.OutputTokens);
    }

    [Fact]
    public async Task 非推理型截断_重试只抬升预算不发推理参数()
    {
        var client = new ScriptedClient(
        [
            Response("{\"entities\":[", reasoning: 0, output: 900),
            Response("{\"ok\":true}", reasoning: 0, output: 20)
        ]);

        var result = await AiStructuredInvoker.InvokeAsync(client, Prompt(), 900,
            static text => !string.IsNullOrWhiteSpace(text) && text.Contains("\"ok\"", StringComparison.Ordinal));

        Assert.Equal(2, client.CallCount);
        Assert.False(result.ReasoningDisabled);
        Assert.Null(client.Options[1]!.Reasoning);
        Assert.Equal(3_600, client.Options[1]!.MaxOutputTokens);
    }

    [Fact]
    public async Task 显式重试预算_按指定上限抬升()
    {
        var client = new ScriptedClient(
        [
            Response(string.Empty, reasoning: 2_500, output: 2_500),
            Response("{\"ok\":true}", reasoning: 0, output: 40)
        ]);

        var result = await AiStructuredInvoker.InvokeAsync(client, Prompt(), 2_500,
            static text => !string.IsNullOrWhiteSpace(text), retryMaxOutputTokens: 16_000);

        Assert.Equal(2, client.CallCount);
        Assert.True(result.ReasoningDisabled);
        Assert.Equal(ReasoningEffort.None, client.Options[1]!.Reasoning!.Effort);
        Assert.Equal(16_000, client.Options[1]!.MaxOutputTokens);
    }

    [Fact]
    public async Task 两轮仍不可用_返回末轮正文并累计用量()
    {
        var client = new ScriptedClient(
        [
            Response(string.Empty, reasoning: 100, output: 100),
            Response("   ", reasoning: 0, output: 5)
        ]);

        var result = await AiStructuredInvoker.InvokeAsync(client, Prompt(), 100,
            static text => !string.IsNullOrWhiteSpace(text));

        Assert.Equal(2, result.Attempts);
        Assert.Equal("   ", result.Text);
        Assert.Equal(105, result.OutputTokens);
    }

    private static ChatMessage Prompt() => new(ChatRole.User, "结构化提取");

    private static ChatResponse Response(string text, long reasoning, int output)
    {
        var usage = new UsageDetails { OutputTokenCount = output, ReasoningTokenCount = reasoning };
        return new ChatResponse(new ChatMessage(ChatRole.Assistant, text)) { Usage = usage };
    }

    private sealed class ScriptedClient(IReadOnlyList<ChatResponse> responses) : IChatClient
    {
        public int CallCount { get; private set; }

        public List<ChatOptions?> Options { get; } = [];

        public async Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages,
            ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            var index = CallCount++;
            Options.Add(options);
            await Task.Yield();
            cancellationToken.ThrowIfCancellationRequested();
            return responses[Math.Min(index, responses.Count - 1)];
        }

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages, ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await Task.Yield();
            yield return new ChatResponseUpdate(ChatRole.Assistant, string.Empty);
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
        }
    }
}
