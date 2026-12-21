using MudAdmin.Modules.AiKnowledge.Application.Indexing;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.AiKnowledge.Tests.Indexing;

public sealed class EmbeddingFailureClassifierTests
{
    [Theory]
    [InlineData("input is too long")]
    [InlineData("maximum context length exceeded")]
    [InlineData("too many tokens")]
    [InlineData("请 reduce the length of the input")]
    [InlineData("请求体过大")]
    [InlineData("输入过长")]
    public void 超窗文案应命中(string message)
        => Assert.True(EmbeddingFailureClassifier.IsInputTooLong(new ServiceException(message)));

    [Fact]
    public void 内层异常链含超窗文案应命中()
        => Assert.True(EmbeddingFailureClassifier.IsInputTooLong(
            new ServiceException("包装失败", new InvalidOperationException("tokens exceed limit"))));

    [Theory]
    [InlineData("上游服务返回 500")]
    [InlineData("连接超时")]
    [InlineData("向量维度与配置不一致")]
    public void 非超窗文案不应命中(string message)
        => Assert.False(EmbeddingFailureClassifier.IsInputTooLong(new ServiceException(message)));
}
