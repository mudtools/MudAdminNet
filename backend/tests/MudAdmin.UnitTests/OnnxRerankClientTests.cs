using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using MudAdmin.Ai.Reranking;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.UnitTests;

/// <summary>
/// 本地 ONNX 重排验证。真实模型用例需显式提供
/// <c>MUDADMIN_ONNX_RERANK_MODEL</c> / <c>MUDADMIN_ONNX_RERANK_TOKENIZER</c> 环境变量才执行，
/// 避免常规双 TFM 门禁并行加载 1GB 级模型造成内存压力；未提供时自动跳过。
/// </summary>
public sealed class OnnxRerankClientTests
{
    private static readonly string? ModelPath =
        Environment.GetEnvironmentVariable("MUDADMIN_ONNX_RERANK_MODEL");

    private static readonly string? TokenizerPath =
        Environment.GetEnvironmentVariable("MUDADMIN_ONNX_RERANK_TOKENIZER");

    // CA1861：重复调用的方法参数使用 static readonly 字段
    private static readonly int[] ExpectedIndexes = [0, 1, 2, 3];

    private static bool ModelConfigured
        => !string.IsNullOrWhiteSpace(ModelPath) && File.Exists(ModelPath)
           && !string.IsNullOrWhiteSpace(TokenizerPath) && File.Exists(TokenizerPath);

    [Theory]
    [InlineData("onnx-local", true, true)]
    [InlineData("ONNX-LOCAL", true, true)]
    [InlineData("onnx-local", false, false)]
    [InlineData("remote-rerank", true, false)]
    [InlineData("", true, false)]
    public void 重排路由应在约定模型标识时选择本地实现(string modelKey, bool enabled, bool expected)
    {
        var rag = new AiRagOptions
        {
            OnnxRerankEnabled = enabled,
            OnnxRerankModelKey = "onnx-local"
        };

        Assert.Equal(expected, RerankClientRouter.ShouldUseLocal(modelKey, rag));
    }

    [Fact]
    public async Task 本地重排未配置文件时应抛出业务异常以便检索降级()
    {
        var client = CreateClient(new AiRagOptions
        {
            OnnxRerankEnabled = true,
            OnnxRerankModelKey = "onnx-local",
            OnnxRerankModelPath = @"Z:\not-exists\model.onnx",
            OnnxRerankTokenizerPath = @"Z:\not-exists\sentencepiece.bpe.model"
        });

        await Assert.ThrowsAsync<ServiceException>(() =>
            client.RerankAsync("onnx-local", "如何重置密码", ["文档一"], 1));
    }

    [SkippableFact]
    public async Task 本地重排模型应对相关文档给出更高分且超长文档可截断()
    {
        // 未显式提供模型资产时跳过：常规门禁不强制准备 1GB 级 ONNX。
        Skip.IfNot(ModelConfigured, "未提供 MUDADMIN_ONNX_RERANK_MODEL/TOKENIZER，跳过本地重排验证");

        var client = CreateClient(new AiRagOptions
        {
            OnnxRerankEnabled = true,
            OnnxRerankModelKey = "onnx-local",
            OnnxRerankModelPath = ModelPath!,
            OnnxRerankTokenizerPath = TokenizerPath!,
            OnnxRerankMaxLength = 512,
            OnnxRerankBatchSize = 4
        });
        var documents = new[]
        {
            "系统管理员忘记密码时，可在登录页点击“忘记密码”，通过绑定邮箱重置。",
            "用户可以在个人中心修改头像和昵称。",
            "重置密码需要联系超级管理员，在后台用户管理中执行重置操作。",
            new string('文', 5000)
        };

        var result = await client.RerankAsync("onnx-local", "如何重置系统管理员密码？", documents, documents.Length);

        Assert.Equal(documents.Length, result.Items.Count);
        Assert.Equal(ExpectedIndexes, result.Items.Select(item => item.Index).Order().ToArray());
        Assert.All(result.Items, item => Assert.InRange(item.Score, 0d, 1d));
        var relevant = result.Items.Single(item => item.Index == 0).Score;
        var irrelevant = result.Items.Single(item => item.Index == 1).Score;
        Assert.True(relevant > irrelevant + 0.2,
            $"相关文档得分应显著高于无关文档，实际相关={relevant:F4}、无关={irrelevant:F4}");
    }

    private static OnnxRerankClient CreateClient(AiRagOptions rag)
        => new(Options.Create(new AiOptions { Rag = rag }),
            NullLogger<OnnxRerankClient>.Instance);
}
