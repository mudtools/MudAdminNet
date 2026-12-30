using System.Net;
using System.Net.Sockets;
using System.Runtime.CompilerServices;

using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

using MudAdmin.AI.Chat.Turns;
using MudAdmin.AI.Runtime;
using MudAdmin.Api.Contracts.AI;
using MudAdmin.SharedKernel.Options;

using NSubstitute;

namespace MudAdmin.UnitTests.AI.Chat;

public sealed class AiModelRuntimeGuardTests
{
    private static AIFunction SearchTool()
        => AIFunctionFactory.Create(() => "ok", "search_knowledge");

    private static ChatResponse TextResponse(string text)
        => new([new ChatMessage(ChatRole.Assistant, text)]);

    [Fact]
    public async Task 步骤守卫超步后克隆去工具并追加收口指令且不污染原选项()
    {
        var inner = new DelegateChatClient((_, _, _) => Task.FromResult(TextResponse("ok")));
        var client = new AiRunGuardingChatClient(inner, new AiRunGuardOptions { MaxModelSteps = 2 });
        var options = new ChatOptions { Tools = [SearchTool()] };
        var messages = new[] { new ChatMessage(ChatRole.User, "问题") };

        await client.GetResponseAsync(messages, options, CancellationToken.None);
        await client.GetResponseAsync(messages, options, CancellationToken.None);
        await client.GetResponseAsync(messages, options, CancellationToken.None);

        Assert.Equal(3, inner.CallCount);
        Assert.Single(inner.OptionsHistory[0]!.Tools!);
        Assert.Single(inner.OptionsHistory[1]!.Tools!);
        Assert.Empty(inner.OptionsHistory[2]!.Tools!);
        Assert.Same(ChatToolMode.Auto, inner.OptionsHistory[2]!.ToolMode);
        Assert.Single(options.Tools!);

        var lastMessages = inner.MessageHistory[2];
        Assert.Equal(2, lastMessages.Count);
        Assert.Equal(ChatRole.System, lastMessages[^1].Role);
        Assert.Contains("已达步骤上限", lastMessages[^1].Text, StringComparison.Ordinal);
        Assert.Single(inner.MessageHistory[0]);
    }

    [Fact]
    public async Task 步骤守卫关闭或无工具请求不计步也不收口()
    {
        var innerDisabled = new DelegateChatClient((_, _, _) => Task.FromResult(TextResponse("ok")));
        var disabledClient = new AiRunGuardingChatClient(innerDisabled,
            new AiRunGuardOptions { MaxModelSteps = 1, EnableStepGuard = false });
        var options = new ChatOptions { Tools = [SearchTool()] };
        var messages = new[] { new ChatMessage(ChatRole.User, "问题") };

        for (var i = 0; i < 4; i++)
        {
            await disabledClient.GetResponseAsync(messages, options, CancellationToken.None);
            Assert.Single(innerDisabled.OptionsHistory[i]!.Tools!);
            Assert.Single(innerDisabled.MessageHistory[i]);
        }

        var innerNoTools = new DelegateChatClient((_, _, _) => Task.FromResult(TextResponse("ok")));
        var noToolsClient = new AiRunGuardingChatClient(innerNoTools,
            new AiRunGuardOptions { MaxModelSteps = 1, EnableStepGuard = true });
        var emptyToolOptions = new ChatOptions { Tools = [] };
        for (var i = 0; i < 3; i++)
        {
            await noToolsClient.GetResponseAsync(messages, emptyToolOptions, CancellationToken.None);
            Assert.Empty(innerNoTools.OptionsHistory[i]!.Tools!);
            Assert.Single(innerNoTools.MessageHistory[i]);
        }
    }

    [Fact]
    public async Task 强制首检索只认当前轮配对结果且工具缺席时不强制()
    {
        var inner = new DelegateChatClient((_, _, _) => Task.FromResult(TextResponse("ok")));
        var client = new AiRunGuardingChatClient(inner, new AiRunGuardOptions
        {
            MaxModelSteps = 5,
            ForceFirstRetrieval = true,
            ForcedFirstToolName = "search_knowledge"
        });
        var options = new ChatOptions { Tools = [SearchTool()] };
        var historyMessages = new List<ChatMessage>
        {
            new(ChatRole.User, "上一轮"),
            new(ChatRole.Assistant, [new FunctionCallContent("old-call", "search_knowledge")]),
            new(ChatRole.Tool, [new FunctionResultContent("old-call", "旧结果")]),
            new(ChatRole.User, "本轮新问题")
        };

        await client.GetResponseAsync(historyMessages, options, CancellationToken.None);
        var required = Assert.IsType<RequiredChatToolMode>(inner.OptionsHistory[0]!.ToolMode);
        Assert.Equal("search_knowledge", required.RequiredFunctionName);
        Assert.Null(options.ToolMode);

        var inProgress = new List<ChatMessage>(historyMessages)
        {
            new(ChatRole.Assistant, [new FunctionCallContent("new-call", "search_knowledge")])
        };
        await client.GetResponseAsync(inProgress, options, CancellationToken.None);
        Assert.IsType<RequiredChatToolMode>(inner.OptionsHistory[1]!.ToolMode);

        inProgress.Add(new ChatMessage(ChatRole.Tool, [new FunctionResultContent("other-call", "其它工具结果")]));
        await client.GetResponseAsync(inProgress, options, CancellationToken.None);
        Assert.IsType<RequiredChatToolMode>(inner.OptionsHistory[2]!.ToolMode);

        inProgress.Add(new ChatMessage(ChatRole.Tool, [new FunctionResultContent("new-call", "本轮结果")]));
        await client.GetResponseAsync(inProgress, options, CancellationToken.None);
        Assert.False(inner.OptionsHistory[3]!.ToolMode is RequiredChatToolMode);

        var withoutSearch = new ChatOptions
        {
            Tools = [AIFunctionFactory.Create(() => "1", "other_tool")]
        };
        await client.GetResponseAsync(historyMessages, withoutSearch, CancellationToken.None);
        Assert.IsNotType<RequiredChatToolMode>(inner.OptionsHistory[4]!.ToolMode);
    }

    [Fact]
    public async Task 追加输入_下一个模型步合并进消息副本且每条独立并按序()
    {
        var inner = new DelegateChatClient((_, _, _) => Task.FromResult(TextResponse("ok")));
        var handle = new AiChatRunHandle(901, "s", 7, Control(), TimeProvider.System);
        Assert.True(handle.TryEnqueueInput("甲", out _));
        Assert.True(handle.TryEnqueueInput("乙", out _));
        var client = new AiRunGuardingChatClient(inner,
            new AiRunGuardOptions { MaxModelSteps = 5, EnableStepGuard = true, RunHandle = handle });
        var options = new ChatOptions { Tools = [SearchTool()] };
        var messages = new[] { new ChatMessage(ChatRole.User, "问题") };

        await client.GetResponseAsync(messages, options, CancellationToken.None);

        var merged = inner.MessageHistory[0];
        Assert.Equal(3, merged.Count);
        Assert.Same(messages[0], merged[0]);
        Assert.Equal(ChatRole.User, merged[1].Role);
        Assert.Equal("甲", merged[1].Text);
        Assert.Equal(ChatRole.User, merged[2].Role);
        Assert.Equal("乙", merged[2].Text);
    }

    [Fact]
    public async Task 追加输入_同一步骤边界一次性消费且不重复出现()
    {
        var inner = new DelegateChatClient((_, _, _) => Task.FromResult(TextResponse("ok")));
        var handle = new AiChatRunHandle(902, "s", 7, Control(), TimeProvider.System);
        Assert.True(handle.TryEnqueueInput("补充", out _));
        var client = new AiRunGuardingChatClient(inner,
            new AiRunGuardOptions { MaxModelSteps = 5, RunHandle = handle });

        await client.GetResponseAsync([new ChatMessage(ChatRole.User, "问题")],
            new ChatOptions { Tools = [SearchTool()] }, CancellationToken.None);
        await client.GetResponseAsync([new ChatMessage(ChatRole.User, "问题")],
            new ChatOptions { Tools = [SearchTool()] }, CancellationToken.None);

        Assert.Equal(2, inner.MessageHistory[0].Count);
        Assert.Single(inner.MessageHistory[1]);
        Assert.Equal(1, handle.AppendedCount);
    }

    [Fact]
    public async Task 追加输入_已请求停止时不再注入且graceful收口优先()
    {
        var inner = new DelegateChatClient((_, _, _) => Task.FromResult(TextResponse("ok")));
        var handle = new AiChatRunHandle(903, "s", 7, Control(), TimeProvider.System);
        Assert.True(handle.TryEnqueueInput("迟到", out _));
        Assert.True(handle.RequestStop(AiPushStopModes.Graceful));
        var client = new AiRunGuardingChatClient(inner,
            new AiRunGuardOptions { MaxModelSteps = 5, RunHandle = handle });

        await client.GetResponseAsync([new ChatMessage(ChatRole.User, "问题")],
            new ChatOptions { Tools = [SearchTool()] }, CancellationToken.None);

        var messages = inner.MessageHistory[0];
        Assert.Equal(2, messages.Count);
        Assert.Equal(ChatRole.System, messages[^1].Role);
        Assert.Contains("停止指令", messages[^1].Text, StringComparison.Ordinal);
        Assert.DoesNotContain("迟到", string.Join(string.Empty, messages.Select(m => m.Text)),
            StringComparison.Ordinal);
        // graceful 收口必须去工具并切回 Auto，避免模型在停止边界继续发起工具调用
        Assert.NotNull(inner.OptionsHistory[0]);
        Assert.Empty(inner.OptionsHistory[0]!.Tools);
        Assert.Equal(ChatToolMode.Auto, inner.OptionsHistory[0]!.ToolMode);
    }

    [Fact]
    public async Task 追加输入_无步骤守卫或无工具时仍在模型步合并()
    {
        var innerDisabled = new DelegateChatClient((_, _, _) => Task.FromResult(TextResponse("ok")));
        var disabledHandle = new AiChatRunHandle(904, "s", 7, Control(), TimeProvider.System);
        Assert.True(disabledHandle.TryEnqueueInput("直连", out _));
        var disabledClient = new AiRunGuardingChatClient(innerDisabled,
            new AiRunGuardOptions { MaxModelSteps = 1, EnableStepGuard = false, RunHandle = disabledHandle });

        await disabledClient.GetResponseAsync([new ChatMessage(ChatRole.User, "问题")],
            new ChatOptions { Tools = [SearchTool()] }, CancellationToken.None);
        Assert.Equal(2, innerDisabled.MessageHistory[0].Count);
        Assert.Equal("直连", innerDisabled.MessageHistory[0][^1].Text);

        var innerNoTools = new DelegateChatClient((_, _, _) => Task.FromResult(TextResponse("ok")));
        var noToolsHandle = new AiChatRunHandle(905, "s", 7, Control(), TimeProvider.System);
        Assert.True(noToolsHandle.TryEnqueueInput("无工具", out _));
        var noToolsClient = new AiRunGuardingChatClient(innerNoTools,
            new AiRunGuardOptions { MaxModelSteps = 1, RunHandle = noToolsHandle });

        await noToolsClient.GetResponseAsync([new ChatMessage(ChatRole.User, "问题")],
            new ChatOptions { Tools = [] }, CancellationToken.None);
        Assert.Equal(2, innerNoTools.MessageHistory[0].Count);
        Assert.Equal("无工具", innerNoTools.MessageHistory[0][^1].Text);
    }

    private static AiChatRunControlOptions Control(int maxAppendInputs = 3, int maxBytes = 8_192)
        => new()
        {
            Enabled = true,
            MaxAppendInputs = maxAppendInputs,
            MaxPendingInputBytes = maxBytes
        };

    [Fact]
    public async Task 流式路径超步后同样清空工具并追加收口指令()
    {
        var inner = new DelegateChatClient((_, _, _) => Task.FromResult(TextResponse("ok")),
            (_, _, _) => StreamUpdates("chunk"));
        var client = new AiRunGuardingChatClient(inner, new AiRunGuardOptions { MaxModelSteps = 1 });
        var options = new ChatOptions { Tools = [SearchTool()] };
        var messages = new[] { new ChatMessage(ChatRole.User, "问题") };

        await foreach (var _ in client.GetStreamingResponseAsync(messages, options, CancellationToken.None)) { }
        await foreach (var _ in client.GetStreamingResponseAsync(messages, options, CancellationToken.None)) { }

        Assert.Single(inner.OptionsHistory[0]!.Tools!);
        Assert.Empty(inner.OptionsHistory[1]!.Tools!);
        Assert.Equal(ChatRole.System, inner.MessageHistory[1][^1].Role);
        Assert.Single(options.Tools!);
    }

    private static async IAsyncEnumerable<ChatResponseUpdate> StreamUpdates(params string[] texts)
    {
        foreach (var text in texts)
        {
            await Task.Yield();
            yield return new ChatResponseUpdate(ChatRole.Assistant, text);
        }
    }

    private static IOptionsMonitor<AiOptions> RetryMonitor(bool enabled = true, int maxAttempts = 2)
    {
        var monitor = Substitute.For<IOptionsMonitor<AiOptions>>();
        monitor.CurrentValue.Returns(new AiOptions
        {
            Model = new AiModelRuntimeOptions
            {
                Retry = new AiModelRetryOptions
                {
                    Enabled = enabled,
                    MaxAttempts = maxAttempts,
                    BaseDelayMs = 0,
                    MaxDelayMs = 10
                }
            }
        });
        return monitor;
    }

    [Fact]
    public async Task 非流式瞬态错误重试后成功且总调用次数正确()
    {
        var calls = 0;
        var inner = new DelegateChatClient((_, _, _) =>
        {
            calls++;
            if (calls == 1)
            {
                throw new HttpRequestException("限流", null, (HttpStatusCode)429);
            }

            if (calls == 2)
            {
                throw new HttpRequestException("网关错误", null, HttpStatusCode.BadGateway);
            }

            return Task.FromResult(TextResponse("最终回答"));
        });
        var client = new AiRetryingChatClient(inner, RetryMonitor(maxAttempts: 2),
            TimeProvider.System, "m1");

        var result = await client.GetResponseAsync([new ChatMessage(ChatRole.User, "hi")],
            cancellationToken: CancellationToken.None);

        Assert.Equal("最终回答", result.Text);
        Assert.Equal(3, calls);
    }

    [Fact]
    public async Task 非流式瞬态错误重试耗尽后抛出原异常()
    {
        var calls = 0;
        var inner = new DelegateChatClient((_, _, _) =>
        {
            calls++;
            throw new HttpRequestException("服务不可用", null, HttpStatusCode.ServiceUnavailable);
        });
        var client = new AiRetryingChatClient(inner, RetryMonitor(maxAttempts: 2),
            TimeProvider.System, "m1");

        await Assert.ThrowsAsync<HttpRequestException>(() => client.GetResponseAsync(
            [new ChatMessage(ChatRole.User, "hi")], cancellationToken: CancellationToken.None));
        Assert.Equal(3, calls);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest)]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.NotFound)]
    public async Task 非流式非瞬态4xx不重试(HttpStatusCode status)
    {
        var calls = 0;
        var inner = new DelegateChatClient((_, _, _) =>
        {
            calls++;
            throw new HttpRequestException("客户端错误", null, status);
        });
        var client = new AiRetryingChatClient(inner, RetryMonitor(maxAttempts: 3),
            TimeProvider.System, "m1");

        await Assert.ThrowsAsync<HttpRequestException>(() => client.GetResponseAsync(
            [new ChatMessage(ChatRole.User, "hi")], cancellationToken: CancellationToken.None));
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task 重试关闭或调用方取消时瞬态异常不重试()
    {
        var disabledCalls = 0;
        var disabledInner = new DelegateChatClient((_, _, _) =>
        {
            disabledCalls++;
            throw new HttpRequestException("超时", null, HttpStatusCode.RequestTimeout);
        });
        var disabledClient = new AiRetryingChatClient(disabledInner, RetryMonitor(enabled: false),
            TimeProvider.System, "m1");
        await Assert.ThrowsAsync<HttpRequestException>(() => disabledClient.GetResponseAsync(
            [new ChatMessage(ChatRole.User, "hi")], cancellationToken: CancellationToken.None));
        Assert.Equal(1, disabledCalls);

        using var cts = new CancellationTokenSource();
        var cancelledCalls = 0;
        var cancelledInner = new DelegateChatClient((_, _, _) =>
        {
            cancelledCalls++;
            cts.Cancel();
            throw new HttpRequestException("连接中断", null, HttpStatusCode.ServiceUnavailable);
        });
        var cancelledClient = new AiRetryingChatClient(cancelledInner, RetryMonitor(maxAttempts: 3),
            TimeProvider.System, "m1");
        await Assert.ThrowsAsync<HttpRequestException>(() => cancelledClient.GetResponseAsync(
            [new ChatMessage(ChatRole.User, "hi")], cancellationToken: cts.Token));
        Assert.Equal(1, cancelledCalls);
    }

    [Fact]
    public async Task 流式首帧前瞬态失败可重试且不重复输出首帧()
    {
        var attempt = 0;
        var inner = new DelegateChatClient((_, _, _) => Task.FromResult(TextResponse("unused")),
            (_, _, ct) =>
            {
                attempt++;
                return attempt == 1
                    ? FailingStreamBeforeFirst(HttpStatusCode.TooManyRequests, ct)
                    : StreamUpdates("第一段", "第二段");
            });
        var client = new AiRetryingChatClient(inner, RetryMonitor(maxAttempts: 2),
            TimeProvider.System, "m1");

        var texts = new List<string>();
        await foreach (var update in client.GetStreamingResponseAsync(
                           [new ChatMessage(ChatRole.User, "hi")], cancellationToken: CancellationToken.None))
        {
            texts.Add(update.Text);
        }

        Assert.Equal(2, attempt);
        Assert.Equal(["第一段", "第二段"], texts);
    }

    [Fact]
    public async Task 流式交付增量后异常不重试且原样上抛()
    {
        var attempt = 0;
        var inner = new DelegateChatClient((_, _, _) => Task.FromResult(TextResponse("unused")),
            (_, _, ct) =>
            {
                attempt++;
                return FailAfterFirstUpdate(ct);
            });
        var client = new AiRetryingChatClient(inner, RetryMonitor(maxAttempts: 3),
            TimeProvider.System, "m1");

        var texts = new List<string>();
        await Assert.ThrowsAsync<HttpRequestException>(async () =>
        {
            await foreach (var update in client.GetStreamingResponseAsync(
                               [new ChatMessage(ChatRole.User, "hi")], cancellationToken: CancellationToken.None))
            {
                texts.Add(update.Text);
            }
        });

        Assert.Equal(1, attempt);
        Assert.Equal(["已交付增量"], texts);
    }

    private static async IAsyncEnumerable<ChatResponseUpdate> FailingStreamBeforeFirst(
        HttpStatusCode status,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        await Task.Yield();
        var fail = status != 0;
        if (fail)
        {
            throw new HttpRequestException("首帧前失败", null, status);
        }

        yield break;
    }

    private static async IAsyncEnumerable<ChatResponseUpdate> FailAfterFirstUpdate(
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        await Task.Yield();
        yield return new ChatResponseUpdate(ChatRole.Assistant, "已交付增量");
        await Task.Yield();
        throw new HttpRequestException("流中断", null, HttpStatusCode.ServiceUnavailable);
    }

    [Fact]
    public void 瞬态判定覆盖内层套接字与超时异常并排除普通4xx()
    {
        Assert.True(AiRetryingChatClient.IsTransient(new InvalidOperationException("外层包装",
            new SocketException())));
        Assert.True(AiRetryingChatClient.IsTransient(new InvalidOperationException("包装超时",
            new OperationCanceledException())));
        Assert.True(AiRetryingChatClient.IsTransient(new HttpRequestException("无状态码网络错误")));
        Assert.True(AiRetryingChatClient.IsTransient(new HttpRequestException("408", null,
            HttpStatusCode.RequestTimeout)));
        Assert.False(AiRetryingChatClient.IsTransient(new HttpRequestException("400", null,
            HttpStatusCode.BadRequest)));
        Assert.False(AiRetryingChatClient.IsTransient(new ArgumentException("参数错误")));
    }

    [Fact]
    public void 退避延迟零基数为零且指数退避不超过上限()
    {
        Assert.Equal(TimeSpan.Zero, AiRetryingChatClient.ComputeDelay(
            new AiModelRetryOptions { BaseDelayMs = 0, MaxDelayMs = 1000 }, 3));

        var retry = new AiModelRetryOptions { BaseDelayMs = 100, MaxDelayMs = 250 };
        for (var index = 0; index < 8; index++)
        {
            var delay = AiRetryingChatClient.ComputeDelay(retry, index);
            Assert.InRange(delay.TotalMilliseconds, 1, 250);
        }
    }

    private sealed class DelegateChatClient(
        Func<IEnumerable<ChatMessage>, ChatOptions?, CancellationToken, Task<ChatResponse>> respond,
        Func<IEnumerable<ChatMessage>, ChatOptions?, CancellationToken, IAsyncEnumerable<ChatResponseUpdate>>? stream = null)
        : IChatClient
    {
        public int CallCount { get; private set; }

        public List<ChatOptions?> OptionsHistory { get; } = [];

        public List<IReadOnlyList<ChatMessage>> MessageHistory { get; } = [];

        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages,
            ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            CallCount++;
            OptionsHistory.Add(options);
            MessageHistory.Add(messages.ToArray());
            return respond(messages, options, cancellationToken);
        }

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages,
            ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            CallCount++;
            OptionsHistory.Add(options);
            MessageHistory.Add(messages.ToArray());
            return stream!(messages, options, cancellationToken);
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
        }
    }
}
