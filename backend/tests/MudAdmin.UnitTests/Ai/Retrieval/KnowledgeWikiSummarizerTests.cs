using System.Runtime.CompilerServices;

using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using MudAdmin.AI;
using MudAdmin.AI.Retrieval;
using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.SharedKernel.Options;

using NSubstitute;

using MudAdmin.AI.Models;
namespace MudAdmin.UnitTests.Ai.Retrieval;

/// <summary>
/// Wiki 摘要适配器测试：JSON 解析（含关键词）、纯文本兜底、JSON 缺字段不误当摘要、
/// 无模型/调用失败降级、超长正文截断与 Compile 场景用量归因。
/// </summary>
public sealed class KnowledgeWikiSummarizerTests
{
    private static readonly AiModelDescriptor Model = new(
        1, "chat", "对话模型", "openai", "https://example.invalid/v1", "gpt-4o", "sk-test",
        30, 20, null, true, true);

    [Fact]
    public async Task 成功解析摘要与关键词并按Compile场景记账()
    {
        var chat = new ScriptedChatClient("{\"summary\":\"一句话摘要\",\"keywords\":\"甲,乙,丙\"}");
        var usage = Substitute.For<IAiUsageRecorder>();
        var summarizer = Create(chat, usage);

        var result = await summarizer.SummarizeAsync(Request("正文内容"));

        Assert.Equal("一句话摘要", result.Summary);
        Assert.Equal("甲,乙,丙", result.Keywords);
        Assert.Null(result.Note);
        await usage.Received(1).RecordAsync(Arg.Is<long>(id => id == 7),
            Arg.Is<string>(key => key == "chat"), Arg.Any<string?>(), "compile",
            Arg.Any<long>(), Arg.Any<int>(), Arg.Any<int>(), true, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task JSON缺失时纯文本作为摘要兜底()
    {
        var chat = new ScriptedChatClient("这是一段没有 JSON 的纯文本摘要");
        var summarizer = Create(chat);

        var result = await summarizer.SummarizeAsync(Request("正文内容"));

        Assert.Equal("这是一段没有 JSON 的纯文本摘要", result.Summary);
        Assert.Null(result.Keywords);
        Assert.Null(result.Note);
    }

    [Fact]
    public async Task JSON存在但缺少summary_不把JSON原文当摘要()
    {
        var chat = new ScriptedChatClient("{\"other\":1}");
        var summarizer = Create(chat);

        var result = await summarizer.SummarizeAsync(Request("正文内容"));

        Assert.Null(result.Summary);
        Assert.Null(result.Keywords);
        Assert.Equal("模型输出无法解析", result.Note);
    }

    [Fact]
    public async Task 无可用模型_返回空产物与注记()
    {
        var chat = new ScriptedChatClient("不应被调用");
        var registry = Substitute.For<IAiModelRegistry>();
        registry.ListEnabledAsync(Arg.Any<CancellationToken>()).Returns([]);
        var summarizer = Create(chat, registry: registry);

        var result = await summarizer.SummarizeAsync(Request("正文内容"));

        Assert.Null(result.Summary);
        Assert.Null(result.Keywords);
        Assert.Equal("无可用聊天模型", result.Note);
        Assert.Equal(0, chat.CallCount);
    }

    [Fact]
    public async Task 调用异常_返回空产物且不抛出()
    {
        var chat = new ScriptedChatClient("unused") { FailWith = new HttpRequestException("上游 503") };
        var summarizer = Create(chat);

        var result = await summarizer.SummarizeAsync(Request("正文内容"));

        Assert.Null(result.Summary);
        Assert.Equal("摘要调用失败", result.Note);
    }

    [Fact]
    public async Task 超长正文按预算截断进入提示词()
    {
        var chat = new ScriptedChatClient("{\"summary\":\"摘要\",\"keywords\":\"a,b\"}");
        var summarizer = Create(chat);
        var content = new string('字', KnowledgeWikiSummarizer.MaxContentChars) + "结尾标记";

        var result = await summarizer.SummarizeAsync(Request(content));

        var prompt = chat.Messages.Single().Text;
        Assert.DoesNotContain("结尾标记", prompt, StringComparison.Ordinal);
        Assert.Contains(new string('字', KnowledgeWikiSummarizer.MaxContentChars), prompt, StringComparison.Ordinal);
        Assert.NotNull(result.Summary);
    }

    private static AiKnowledgeWikiRequest Request(string content) =>
        new(7, "文档标题", content, SectionTitle: null);

    private static KnowledgeWikiSummarizer Create(ScriptedChatClient chat,
        IAiUsageRecorder? usageRecorder = null, IAiModelRegistry? registry = null)
    {
        var models = registry ?? Substitute.For<IAiModelRegistry>();
        if (registry is null)
        {
            models.ListEnabledAsync(Arg.Any<CancellationToken>()).Returns([Model]);
        }

        return new KnowledgeWikiSummarizer(models, new StubProvider(chat),
            NullLoggerFactory.Instance, [], Options.Create(new AiRagOptions()), TimeProvider.System, usageRecorder);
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
        public int CallCount { get; private set; }

        public Exception? FailWith { get; init; }

        public List<ChatMessage> Messages { get; } = [];

        public async Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages,
            ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            CallCount++;
            Messages.AddRange(messages);
            await Task.Yield();
            cancellationToken.ThrowIfCancellationRequested();
            if (FailWith is not null)
            {
                throw FailWith;
            }

            return new ChatResponse(new ChatMessage(ChatRole.Assistant, reply));
        }

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages, ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            CallCount++;
            Messages.AddRange(messages);
            await Task.Yield();
            cancellationToken.ThrowIfCancellationRequested();
            yield return new ChatResponseUpdate(ChatRole.Assistant, reply);
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
        }
    }
}
