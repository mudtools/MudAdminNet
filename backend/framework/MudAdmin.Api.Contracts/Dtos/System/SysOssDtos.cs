using MudAdmin.SharedKernel.Attributes;

namespace MudAdmin.Api.Contracts.Dtos.System;

/// <summary>OSS 对象视图（对应源 SysOssVo）</summary>
public class SysOssVo
{
    /// <summary>对象存储主键</summary>
    public long OssId { get; set; }

    /// <summary>文件名（对象 key）</summary>
    public string? FileName { get; set; }

    /// <summary>原名</summary>
    public string? OriginalName { get; set; }

    /// <summary>文件后缀名</summary>
    public string? FileSuffix { get; set; }

    /// <summary>URL地址</summary>
    public string? Url { get; set; }

    /// <summary>服务商（配置 key）</summary>
    public string? Service { get; set; }

    /// <summary>创建者</summary>
    public long? CreateBy { get; set; }

    /// <summary>创建者账号（翻译回填，源 @Translation(USER_ID_TO_NAME, mapper = "createBy")）</summary>
    [Translation(TranslationType.UserIdToName, Mapper = nameof(CreateBy))]
    public string? CreateByName { get; set; }

    /// <summary>创建时间（yyyy-MM-dd HH:mm:ss）</summary>
    public DateTime? CreateTime { get; set; }

    /// <summary>更新时间（yyyy-MM-dd HH:mm:ss）</summary>
    public DateTime? UpdateTime { get; set; }
}

/// <summary>OSS 上传响应（对应源 SysOssUploadVo：url/fileName/ossId）</summary>
public class SysOssUploadVo
{
    /// <summary>文件访问地址</summary>
    public string? Url { get; set; }

    /// <summary>原始文件名</summary>
    public string? FileName { get; set; }

    /// <summary>OSS 对象 ID（头像等字段存该值）</summary>
    public string? OssId { get; set; }

    /// <summary>存储对象 key（事务补偿删除用；不外暴露给前端）</summary>
    public string? ObjectKey { get; set; }

    /// <summary>存储服务商（决定用哪个 provider 补偿删除）</summary>
    public string? Service { get; set; }
}

/// <summary>OSS 下载响应（控制器写入二进制流）</summary>
public sealed record SysOssDownloadVo(byte[] Content, string ContentType, string FileName);

/// <summary>OSS 列表筛选（对应源 SysOssBo：fileName/originalName/service/时间区间）</summary>
public class SysOssBo
{
    /// <summary>文件名</summary>
    public string? FileName { get; set; }

    /// <summary>原名</summary>
    public string? OriginalName { get; set; }

    /// <summary>服务商</summary>
    public string? Service { get; set; }
}
