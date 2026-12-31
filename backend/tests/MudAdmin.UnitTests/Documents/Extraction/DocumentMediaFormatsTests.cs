using MudAdmin.Api.Contracts.Documents;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.UnitTests.Documents.Extraction;

/// <summary>
/// 音视频特判与知识文档上限：白名单之外给出专用文案，上限默认 128MB。
/// </summary>
public sealed class DocumentMediaFormatsTests
{
    [Theory]
    [InlineData(".mp3")]
    [InlineData(".MP4")]
    [InlineData(".wav")]
    [InlineData(".m4a")]
    [InlineData(".avi")]
    [InlineData(".mov")]
    [InlineData(".mkv")]
    public void 音视频扩展名应被识别(string extension)
    {
        Assert.True(DocumentMediaFormats.IsAudioVideo(extension));
    }

    [Theory]
    [InlineData(".pdf")]
    [InlineData(".eml")]
    [InlineData(".epub")]
    [InlineData("")]
    [InlineData(null)]
    public void 文档类与空扩展名不应误判为音视频(string? extension)
    {
        Assert.False(DocumentMediaFormats.IsAudioVideo(extension));
    }

    [Fact]
    public void 拒绝文案为专用提示()
    {
        Assert.Equal("不支持音/视频格式", DocumentMediaFormats.RejectedMessage);
    }

    [Fact]
    public void 知识文档默认上限为128MB()
    {
        Assert.Equal(128 * 1024 * 1024, new AiRagOptions().MaxDocumentBytes);
    }

    [Theory]
    [InlineData(".doc", ".docx")]
    [InlineData(".DOC", ".docx")]
    [InlineData(".xls", ".xlsx")]
    [InlineData(".ppt", ".pptx")]
    public void 旧版Office格式应给出转换指引(string extension, string target)
    {
        Assert.True(LegacyOfficeFormats.IsLegacy(extension));
        var message = LegacyOfficeFormats.RejectionMessage(extension);
        Assert.NotNull(message);
        Assert.Contains(extension, message, StringComparison.Ordinal);
        Assert.Contains(target, message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(".docx")]
    [InlineData(".xlsx")]
    [InlineData(".pptx")]
    [InlineData(".pdf")]
    [InlineData("")]
    [InlineData(null)]
    public void 新格式与空扩展名不应判为旧版Office(string? extension)
    {
        Assert.False(LegacyOfficeFormats.IsLegacy(extension));
        Assert.Null(LegacyOfficeFormats.RejectionMessage(extension));
    }
}
