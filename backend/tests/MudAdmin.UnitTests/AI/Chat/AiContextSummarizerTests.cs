using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using MudAdmin.AI;
using MudAdmin.AI.Chat;
using MudAdmin.Api.Contracts.AI;
using MudAdmin.SharedKernel.Options;

using NSubstitute;

using MudAdmin.AI.Models;
namespace MudAdmin.UnitTests.AI.Chat;

/// <summary>
/// 上下文摘要压缩开关（docs/需求说明-05-AI.md）：
/// 关闭 <c>Ai:Rag:Compaction:Enabled</c> 时不调用模型，直接回退规则拼接。
/// </summary>
public sealed class AiContextSummarizerTests
{
    [Fact]
    public async Task 关闭压缩开关应直接返回空且不调用模型()
    {
        var clientProvider = Substitute.For<IAiChatClientProvider>();
        var options = Substitute.For<IOptionsMonitor<AiOptions>>();
        options.CurrentValue.Returns(new AiOptions
        {
            Rag = new AiRagOptions
            {
                Compaction = new AiCompactionOptions { Enabled = false }
            }
        });
        var summarizer = new AiContextSummarizer(clientProvider, NullLoggerFactory.Instance, options);

        var result = await summarizer.SummarizeAsync(null!,
            [new AiChatHistoryMessage("user", "问题"), new AiChatHistoryMessage("assistant", "回答")]);

        Assert.Null(result);
        clientProvider.DidNotReceiveWithAnyArgs().GetClient(default!);
    }

    [Fact]
    public async Task 无裁剪历史应直接返回空()
    {
        var options = Substitute.For<IOptionsMonitor<AiOptions>>();
        options.CurrentValue.Returns(new AiOptions());

        var summarizer = new AiContextSummarizer(Substitute.For<IAiChatClientProvider>(),
            NullLoggerFactory.Instance, options);

        Assert.Null(await summarizer.SummarizeAsync(null!, []));
    }
}
