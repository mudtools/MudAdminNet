using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.DocumentLibrary.Application;

/// <summary>上传白名单与服务端 MIME 映射；客户端声明只用于比对，不直接落库或回显。</summary>
public static class DocumentUploadPolicy
{
    private static readonly IReadOnlyDictionary<string, string> MimeByExtension =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [".doc"] = "application/msword",
            [".docx"] = "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
            [".xls"] = "application/vnd.ms-excel",
            [".xlsx"] = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            [".xlsm"] = "application/vnd.ms-excel.sheet.macroEnabled.12",
            [".ppt"] = "application/vnd.ms-powerpoint",
            [".pptx"] = "application/vnd.openxmlformats-officedocument.presentationml.presentation",
            [".pdf"] = "application/pdf",
            [".txt"] = "text/plain",
            [".md"] = "text/markdown",
            [".json"] = "application/json",
            [".xml"] = "application/xml",
            [".log"] = "text/plain",
            [".csv"] = "text/csv",
            [".png"] = "image/png",
            [".jpg"] = "image/jpeg",
            [".jpeg"] = "image/jpeg",
            [".gif"] = "image/gif",
            [".webp"] = "image/webp",
            [".bmp"] = "image/bmp",
            [".zip"] = "application/zip",
            [".rar"] = "application/vnd.rar",
            [".7z"] = "application/x-7z-compressed",
            [".mp3"] = "audio/mpeg",
            [".mp4"] = "video/mp4",
            [".webm"] = "video/webm",
            [".wav"] = "audio/wav"
        };

    public static (string Suffix, string ContentType) Resolve(string fileName, string? declaredContentType,
        IEnumerable<string> allowedExtensions)
    {
        var suffix = Path.GetExtension(fileName).ToLowerInvariant();
        if (!MimeByExtension.TryGetValue(suffix, out var contentType))
        {
            throw new ServiceException("不支持该文件类型");
        }
        var allowed = allowedExtensions.ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (allowed.Count > 0 && !allowed.Contains(suffix))
        {
            throw new ServiceException("该文件类型不在上传白名单中");
        }
        // 客户端声明只作一致性抽样：缺省或通用 octet-stream 视为"未声明"，
        // 落库与服务端回显始终使用按扩展名判定的安全 MIME。
        var declared = declaredContentType?.Split(';', 2)[0].Trim();
        if (!string.IsNullOrEmpty(declared)
            && !string.Equals(declared, "application/octet-stream", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(declared, contentType, StringComparison.OrdinalIgnoreCase))
        {
            throw new ServiceException("文件类型与扩展名不匹配");
        }
        return (suffix, contentType);
    }
}
