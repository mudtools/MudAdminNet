using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Documents.Generation;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.UnitTests.Documents.Generation;

/// <summary>
/// docx 受控生成（docs/需求说明-05-AI.md M3）：只验证产出是合法 docx 包与必填校验。
/// </summary>
public sealed class DocumentGenerateTests
{
    private static readonly OfficeDocumentDocxGenerator Generator = new();

    [Fact]
    public void 生成docx产出合法压缩包()
    {
        var result = Generator.Generate(new DocumentDocxRequest("季度总结",
            "# 第一节\n正文 **加粗** 与 *斜体*\n- 列表项\n| 列1 | 列2 |\n|---|---|\n| a | b |\n```\ncode\n```"));

        Assert.True(result.Content.Length > 0);
        Assert.Equal((byte)'P', result.Content[0]);
        Assert.Equal((byte)'K', result.Content[1]);
        Assert.EndsWith(".docx", result.FileName);
        Assert.Contains("wordprocessingml", result.ContentType);
    }

    [Fact]
    public void 空标题拒绝生成()
    {
        Assert.Throws<ServiceException>(() => Generator.Generate(new DocumentDocxRequest("  ", "正文")));
    }
}
