using System.Runtime.CompilerServices;

using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using MudAdmin.AI;
using MudAdmin.AI.Chat.Turns;
using MudAdmin.Application.AI.Ports;
using MudAdmin.SharedKernel.Options;

using MudAdmin.AI.Models;
namespace MudAdmin.UnitTests.AI.Chat;

/// <summary>
/// 编排链路冒烟：MAF <see cref="ChatClientAgent"/> 在单次流式调用内完成多轮工具往返，
/// 验证 Agentic 检索所依赖的「模型发起检索 → 执行 → 回投 → 再发起」循环真实可用。
/// </summary>
public sealed class AiAgenticLoopSmokeTests
{
    [Fact]
    public async Task 单次流式调用_应完成两次工具往返后再收口作答()
    {
        var chat = new TwoRoundChatClient();
        var factory = new AiAgentFactory(new StubProvider(chat),
            new FakeOptionsMonitor<AiOptions>(new AiOptions()), NullLoggerFactory.Instance, TimeProvider.System);
        var model = new AiModelDescriptor(1, "loop-model", "循环模型", "openai",
            "https://api.example.com/v1", "loop-model", "sk-test", 60, 20, null,
            SupportsTools: true, IsDefault: true);
        var search = AIFunctionFactory.Create((Func<string>)(() =>
        {
            chat.ToolRuns.Add("search_knowledge");
            return "命中片段";
        }), "search_knowledge", "检索知识库");
        var readChunk = AIFunctionFactory.Create((Func<string>)(() =>
        {
            chat.ToolRuns.Add("read_chunk");
            return "分段正文";
        }), "read_chunk", "精读分段");

        var agent = factory.Create(model, [search, readChunk], "你是检索助手");
        var session = await agent.CreateSessionAsync();
        var texts = new List<string>();
        var toolStarts = new List<string>();
        await foreach (var update in agent.RunStreamingAsync(
            [new ChatMessage(ChatRole.User, "查一下资料")], session))
        {
            if (!string.IsNullOrEmpty(update.Text))
            {
                texts.Add(update.Text);
            }

            foreach (var content in update.Contents.OfType<FunctionCallContent>())
            {
                toolStarts.Add(content.Name);
            }
        }

        // 一次外层 SSE 会话内：两次工具调用（两轮往返）+ 最后一次收口回答
        Assert.Equal(["search_knowledge", "read_chunk"], toolStarts);
        Assert.Equal(["search_knowledge", "read_chunk"], chat.ToolRuns);
        Assert.Equal(3, chat.Calls);
        Assert.Contains(texts, text => text.Contains("最终答案"));
    }

    private sealed class TwoRoundChatClient : IChatClient
    {
        public int Calls { get; private set; }

        public List<string> ToolRuns { get; } = [];

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages, ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            Calls++;
            var results = messages.SelectMany(message => message.Contents)
                .OfType<FunctionResultContent>().Count();
            await Task.Yield();

            if (results == 0)
            {
                yield return Call("c1", "search_knowledge");
            }
            else if (results == 1)
            {
                yield return Call("c2", "read_chunk");
            }
            else
            {
                yield return new ChatResponseUpdate(ChatRole.Assistant, "最终答案");
            }
        }

        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            Calls++;
            var reply = new ChatMessage(ChatRole.Assistant, "最终答案");
            return Task.FromResult(new ChatResponse(reply) { ModelId = "fake-model" });
        }

        private static ChatResponseUpdate Call(string callId, string name)
            => new(ChatRole.Assistant,
                (IList<AIContent>)[new FunctionCallContent(callId, name)]);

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

    private sealed class FakeOptionsMonitor<T>(T value) : IOptionsMonitor<T>
    {
        public T CurrentValue => value;

        public T Get(string? name) => value;

        public IDisposable? OnChange(Action<T, string?> listener) => null;
    }
}
