namespace MudAdmin.Api.Contracts.Documents;

/// <summary>
/// 音视频扩展名特判：知识库只接收文档类文件，命中原生媒体后缀时给出专用文案，
/// 避免落入「不支持的文档类型」的笼统提示（FR-A.1）。
/// </summary>
public static class DocumentMediaFormats
{
    /// <summary>用户可见的专用拒绝文案。</summary>
    public const string RejectedMessage = "不支持音/视频格式";

    /// <summary>音视频扩展名清单（含前导点）；由 limits 端点下发，避免前端硬编码。</summary>
    public static readonly IReadOnlyList<string> All =
        [".mp3", ".wav", ".m4a", ".aac", ".flac", ".ogg", ".oga", ".wma", ".mid", ".midi",
            ".mp4", ".avi", ".mov", ".mkv", ".wmv", ".flv", ".webm", ".m4v", ".mpeg", ".mpg",
            ".3gp", ".ts"];

    private static readonly HashSet<string> AudioVideoExtensions =
        new(All, StringComparer.OrdinalIgnoreCase);

    /// <summary>是否为明确不支持的音视频扩展名（含前导点，大小写不敏感）。</summary>
    public static bool IsAudioVideo(string? extension)
        => !string.IsNullOrWhiteSpace(extension) && AudioVideoExtensions.Contains(extension);
}
