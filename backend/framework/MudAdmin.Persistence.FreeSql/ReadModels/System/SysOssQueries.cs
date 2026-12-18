using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Domain.System;

namespace MudAdmin.Persistence.FreeSql.ReadModels.System;

/// <summary>OSS 读侧共享投影与后缀 MIME（列表/批量/配置复用，避免多处重复字段映射）</summary>
internal static class SysOssQueries
{
    public static SysOssVo Map(SysOss a) => new()
    {
        OssId = a.OssId,
        FileName = a.FileName,
        OriginalName = a.OriginalName,
        FileSuffix = a.FileSuffix,
        Url = a.Url,
        Service = a.Service,
        CreateBy = a.CreateBy,
        CreateTime = a.CreateTime,
        UpdateTime = a.UpdateTime
    };

    public static SysOssConfigVo Map(SysOssConfig a) => new()
    {
        OssConfigId = a.OssConfigId,
        ConfigKey = a.ConfigKey,
        AccessKey = a.AccessKey,
        SecretKey = a.SecretKey,
        BucketName = a.BucketName,
        Prefix = a.Prefix,
        Domain = a.Domain,
        Endpoint = a.Endpoint,
        IsHttps = a.IsHttps,
        Region = a.Region,
        Status = a.Status,
        AccessPolicy = a.AccessPolicy,
        Ext1 = a.Ext1,
        Ext2 = a.Ext2,
        Remark = a.Remark
    };

    /// <summary>后缀 → 常见 MIME（等价最小实现）</summary>
    public static string FromContentType(string? suffix) => suffix?.ToLowerInvariant() switch
    {
        ".jpg" or ".jpeg" => "image/jpeg",
        ".png" => "image/png",
        ".gif" => "image/gif",
        ".webp" => "image/webp",
        ".svg" => "image/svg+xml",
        ".pdf" => "application/pdf",
        ".txt" or ".log" => "text/plain",
        ".json" => "application/json",
        ".xlsx" => "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
        ".docx" => "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
        ".zip" => "application/zip",
        _ => "application/octet-stream"
    };
}
