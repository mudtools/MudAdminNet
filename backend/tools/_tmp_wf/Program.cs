using System.Runtime.CompilerServices;

using Microsoft.Agents.AI;
using Microsoft.Agents.AI.Workflows;
using Microsoft.Extensions.AI;

var chat = new FakeChatClient();
AIAgent planner = new ChatClientAgent(chat, new ChatClientAgentOptions
{
    Name = "planner",
    ChatOptions = new ChatOptions { Instructions = "你负责提炼任务。" }
});
AIAgent answerer = new ChatClientAgent(chat, new ChatClientAgentOptions
{
    Name = "answerer",
    ChatOptions = new ChatOptions { Instructions = "你负责回答问题。" }
});

var agent = new SequentialWorkflowBuilder(planner, answerer).Build()
    .AsAIAgent(name: "assistant", description: "顺序编排");

// 流式
var updates = new List<string>();
await foreach (var update in agent.RunStreamingAsync([new ChatMessage(ChatRole.User, "查一下时间")]))
{
    if (!string.IsNullOrEmpty(update.Text))
    {
        updates.Add(update.Text);
    }
}

Console.WriteLine("STREAM => " + string.Join("|", updates));
Console.WriteLine("CALLS => " + chat.Calls.Count);

// 会话支持？
try
{
    var session = await agent.CreateSessionAsync();
    var state = await agent.SerializeSessionAsync(session);
    Console.WriteLine("SESSION OK => " + state.GetRawText());
}
catch (Exception ex)
{
    Console.WriteLine("SESSION FAIL => " + ex.GetType().Name + ": " + ex.Message);
}

internal sealed class FakeChatClient : IChatClient
{
    public List<string?> Calls { get; } = [];

    public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        Calls.Add(options?.Instructions);
        return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, Reply(options)))
        {
            ModelId = "fake"
        });
    }

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages,
        ChatOptions? options = null, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        Calls.Add(options?.Instructions);
        await Task.Yield();
        yield return new ChatResponseUpdate(ChatRole.Assistant, Reply(options));
    }

    private static string Reply(ChatOptions? options)
        => options?.Instructions?.Contains("提炼") == true ? "任务：查时间" : "现在 10:00";

    public object? GetService(Type serviceType, object? serviceKey = null) => null;

    public void Dispose()
    {
    }
}
