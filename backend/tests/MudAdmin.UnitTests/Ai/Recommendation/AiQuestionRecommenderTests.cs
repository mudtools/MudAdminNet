using System.Runtime.CompilerServices;

using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using MudAdmin.AI;
using MudAdmin.AI.Recommendation;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.SharedKernel.Options;

using NSubstitute;

using MudAdmin.AI.Models;
namespace MudAdmin.UnitTests.Ai.Recommendation;

/// <summary>
/// 推荐问题（docs/需求说明-05-AI.md）：
/// 关闭/空回答短路、JSON 解析去重限长、超时与异常静默返回空。
/// </summary>
public sealed class AiQuestionRecommenderTests
{
    private static readonly AiModelDescriptor Model = new(
        Id: 1,
        ModelKey: "fake",
        DisplayName: "Fake",
        Provider: "fake",
        BaseUrl: "https://example.com/v1",
        ModelName: "fake",
        ApiKey: "sk-test",
        TimeoutSeconds: 30,
        MaxContextMessages: 20,
        SystemPrompt: null,
        SupportsTools: false,
        IsDefault: true);

    private static AiQuestionRecommendRequest Request(string answer = "这是一段回答")
        => new(Model, "用户问题", answer);

    private static AiQuestionRecommender Build(IChatClient client, AiRecommendationOptions? options = null)
    {
        var monitor = Substitute.For<IOptionsMonitor<AiOptions>>();
        monitor.CurrentValue.Returns(new AiOptions
        {
            Recommendation = options ?? new AiRecommendationOptions()
        });
        return new AiQuestionRecommender(new StubProvider(client), monitor,
            NullLogger<AiQuestionRecommender>.Instance);
    }

    [Fact]
    public async Task 关闭推荐时不调用模型()
    {
        var client = new ScriptedChatClient("[\"问题一\"]");
        var recommender = Build(client, new AiRecommendationOptions { Enabled = false });

        Assert.Empty(await recommender.RecommendAsync(Request()));
        Assert.Equal(0, client.CallCount);
    }

    [Fact]
    public async Task 空回答不调用模型()
    {
        var client = new ScriptedChatClient("[\"问题一\"]");
        var recommender = Build(client);

        Assert.Empty(await recommender.RecommendAsync(Request("   ")));
        Assert.Equal(0, client.CallCount);
    }

    [Fact]
    public async Task 应解析JSON数组并去重限长()
    {
        var client = new ScriptedChatClient(
            "```json\n[\"1. 问题一\", \"问题一\", \"\", \" 问题二 \", \"这是一个明显超过三十个字符上限的推荐问题内容用来验证截断逻辑\"]\n```");
        var recommender = Build(client, new AiRecommendationOptions
        {
            Enabled = true,
            MaxQuestions = 3,
            MaxQuestionChars = 20
        });

        var result = await recommender.RecommendAsync(Request());

        Assert.Equal(["问题一", "问题二"], result);
    }

    [Fact]
    public async Task 非JSON时按行解析并清理编号()
    {
        var client = new ScriptedChatClient("1. 问题一\n2、问题二\n- 问题三");
        var recommender = Build(client, new AiRecommendationOptions { Enabled = true, MaxQuestions = 2 });

        var result = await recommender.RecommendAsync(Request());

        Assert.Equal(["问题一", "问题二"], result);
    }

    [Fact]
    public async Task 超时应静默返回空()
    {
        var client = new ScriptedChatClient("[\"问题一\"]") { Delay = TimeSpan.FromSeconds(2) };
        var recommender = Build(client, new AiRecommendationOptions { Enabled = true, TimeoutMs = 200 });

        Assert.Empty(await recommender.RecommendAsync(Request()));
    }

    [Fact]
    public async Task 模型异常应静默返回空()
    {
        var client = new ScriptedChatClient("[\"问题一\"]")
        {
            FailWith = new InvalidOperationException("upstream down")
        };
        var recommender = Build(client);

        Assert.Empty(await recommender.RecommendAsync(Request()));
    }

    private sealed class StubProvider(IChatClient client) : IAiChatClientProvider
    {
        public IChatClient GetClient(AiModelDescriptor model) => client;

        public IChatClient CreateTransient(AiModelDescriptor model) => client;

        public void Release(string modelKey)
        {
        }
    }

    /// <summary>按脚本返回单条回复的 IChatClient（可注入延迟与异常）。</summary>
    private sealed class ScriptedChatClient(string reply) : IChatClient
    {
        public int CallCount { get; private set; }

        public Exception? FailWith { get; init; }

        public TimeSpan Delay { get; init; } = TimeSpan.Zero;

        public async Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages,
            ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            CallCount++;
            if (FailWith is not null)
            {
                throw FailWith;
            }
            if (Delay > TimeSpan.Zero)
            {
                await Task.Delay(Delay, cancellationToken);
            }
            return new ChatResponse(new ChatMessage(ChatRole.Assistant, reply));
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
}
