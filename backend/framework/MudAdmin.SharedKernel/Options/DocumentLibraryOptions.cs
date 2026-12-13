namespace MudAdmin.SharedKernel.Options;

/// <summary>文档中心部署参数；所有键均由上传用例、分享用例与清理任务实际消费。</summary>
public sealed class DocumentLibraryOptions
{
    public const string SectionName = "DocumentLibrary";

    /// <summary>文档专用 OSS 配置键；未配置时回退本地私有目录。</summary>
    public string OssConfigKey { get; set; } = "document-library";

    /// <summary>
    /// 单文件上传上限（字节）。与 <see cref="OssOptions.MaxFileSize"/> 是两条通道各自的上限（文档上传 vs 通用 OSS），
    /// 互不覆盖；宿主启动时取两者较大值设置 Kestrel 请求体上限，运行时再按各自的值校验。
    /// 属内部调优：默认值即最佳实践，需要放宽时用 <c>DocumentLibrary__MaxUploadBytes</c> 注入。
    /// </summary>
    public long MaxUploadBytes { get; set; } = 104857600;

    /// <summary>允许上传的扩展名（小写、含点）；MIME 必须与服务端映射一致。</summary>
    public string[] AllowedExtensions { get; set; } =
    [
        ".doc", ".docx", ".xls", ".xlsx", ".xlsm", ".ppt", ".pptx", ".pdf",
        ".txt", ".md", ".json", ".xml", ".log", ".csv",
        ".png", ".jpg", ".jpeg", ".gif", ".webp", ".bmp",
        ".zip", ".rar", ".7z", ".mp3", ".mp4", ".webm", ".wav"
    ];

    /// <summary>创建分享时的默认有效天数。</summary>
    public int ShareDefaultExpireDays { get; set; } = 7;

    /// <summary>分享有效期上限（天）；由服务端强制，前端不再提供“长期有效”。</summary>
    public int ShareMaxExpireDays { get; set; } = 365;

    /// <summary>批量操作（删除/恢复/彻底删除/下载）单次最大文档数。</summary>
    public int BatchOperationMaxCount { get; set; } = 50;

    /// <summary>批量下载总大小上限（字节）。</summary>
    public long BatchDownloadMaxBytes { get; set; } = 200 * 1024 * 1024;
}
