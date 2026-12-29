using System.Runtime.CompilerServices;
using System.Text.Json;

using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;

using NSubstitute;

using MudAdmin.SharedKernel.Constants;
using MudAdmin.AI;
using MudAdmin.AI.Retrieval;
using MudAdmin.Api.Contracts.AI;
using MudAdmin.Application.AI.Ports;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.AI;
using MudAdmin.Domain.System;

using MudAdmin.AI.Models;
namespace MudAdmin.UnitTests.AI.Retrieval;

/// <summary>
/// 索引期文档元数据抽取：声明键过滤、枚举白名单、组合值拆分与失败降级。
/// </summary>
public class MetadataExtractorTests
{
    private static readonly AiMetadataField[] Schema =
    [
        new("分类", Enum: ["制度", "报告"]),
        new("关键词"),
        new("密级", Enum: ["公开", "内部"]),
    ];

    [Fact]
    public async Task 只保留声明键并丢弃模型多给的键()
    {
        var extractor = Create("""{"分类":"制度","关键词":"考勤","作者":"张三"}""", out _);

        var result = await extractor.ExtractAsync(Request());

        Assert.Null(result.Note);
        using var fields = JsonDocument.Parse(result.FieldsJson!);
        Assert.Equal(["分类", "关键词"], fields.RootElement.EnumerateObject().Select(p => p.Name).Order());
    }

    [Fact]
    public async Task 枚举字段落在白名单之外的取值应整键丢弃()
    {
        var extractor = Create("""{"分类":"通知","密级":"公开"}""", out _);

        var result = await extractor.ExtractAsync(Request());

        using var fields = JsonDocument.Parse(result.FieldsJson!);
        Assert.False(fields.RootElement.TryGetProperty("分类", out _));
        Assert.Equal("公开", fields.RootElement.GetProperty("密级").GetString());
    }

    [Fact]
    public async Task 组合值应按分隔符拆成多值并逐项过枚举()
    {
        var extractor = Create("""{"关键词":"考勤、请假,加班","密级":"公开|内部"}""", out _);

        var result = await extractor.ExtractAsync(Request());

        using var fields = JsonDocument.Parse(result.FieldsJson!);
        Assert.Equal(["考勤", "请假", "加班"],
            fields.RootElement.GetProperty("关键词").EnumerateArray().Select(a => a.GetString()));
        // 拆分后逐项过枚举：两项都在白名单内，整键保留。
        Assert.Equal(["公开", "内部"],
            fields.RootElement.GetProperty("密级").EnumerateArray().Select(a => a.GetString()));
    }

    [Fact]
    public async Task 组合值拆分后全部落在枚举外应整键丢弃()
    {
        var extractor = Create("""{"密级":"机密|绝密"}""", out _);

        var result = await extractor.ExtractAsync(Request());

        Assert.Null(result.FieldsJson);
    }

    [Fact]
    public async Task 代码块包裹与前后说明文字应仍能解析()
    {
        var extractor = Create("好的，结果如下：\n```json\n{\"分类\":\"报告\"}\n```\n以上。", out _);

        var result = await extractor.ExtractAsync(Request());

        using var fields = JsonDocument.Parse(result.FieldsJson!);
        Assert.Equal("报告", fields.RootElement.GetProperty("分类").GetString());
    }

    [Fact]
    public async Task 非法输出应返回空字段且不抛()
    {
        var extractor = Create("这不是 JSON", out _);

        var result = await extractor.ExtractAsync(Request());

        Assert.Null(result.FieldsJson);
        Assert.Null(result.Note);
    }

    [Fact]
    public async Task 调用失败应只留注记且不抛出()
    {
        // 索引期内部调用不占对话配额：失败只落账，不再预扣/归还
        var extractor = Create("{}", out _, clientOverride: new ThrowingChatClient());

        var result = await extractor.ExtractAsync(Request());

        Assert.Null(result.FieldsJson);
        Assert.Contains("抽取失败", result.Note);
    }

    private static AiMetadataExtractionRequest Request()
        => new(Schema, "本制度规定了考勤与请假流程。", 7);

    private static MetadataExtractor Create(string reply, out ScriptedChatClient client,
        IChatClient? clientOverride = null)
    {
        var repository = Substitute.For<ISysAiModelRepository>();
        repository.GetDefaultAsync(AiModelTypes.Chat, Arg.Any<CancellationToken>())
            .Returns(new SysAiModel
            {
                Id = 1,
                ModelKey = "chat",
                ModelType = AiModelTypes.Chat,
                BaseUrl = "http://localhost",
                ModelName = "fake",
                ApiKey = "key",
                TimeoutSeconds = 30,
                MaxContextMessages = 20,
                Temperature = 0,
                TopP = 0.9,
                MaxOutputTokens = 400
            });
        client = new ScriptedChatClient(reply);
        var provider = Substitute.For<IAiChatClientProvider>();
        provider.GetClient(Arg.Any<AiModelDescriptor>()).Returns(clientOverride ?? client);
        return new MetadataExtractor(repository, provider, NullLogger<MetadataExtractor>.Instance);
    }

    private sealed class ScriptedChatClient(string reply) : IChatClient
    {
        public int CallCount { get; private set; }

        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages,
            ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            CallCount++;
            return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, reply)));
        }

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages, ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await Task.CompletedTask;
            yield break;
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
        }
    }

    private sealed class ThrowingChatClient : IChatClient
    {
        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages,
            ChatOptions? options = null, CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("模型不可用");

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages, ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await Task.CompletedTask;
            yield break;
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
        }
    }
}
