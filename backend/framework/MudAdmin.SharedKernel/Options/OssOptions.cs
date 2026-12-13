namespace MudAdmin.SharedKernel.Options;

/// <summary>
/// 对象存储本地磁盘配置（源端多配置为 sys_oss_config；本地实现取应用配置，便于开发/内网部署）。
/// PublicBase 为对外访问前缀，需与静态文件中间件映射一致（默认 /upload）。
/// </summary>
public sealed class OssOptions
{
    /// <summary>本地存储根目录（相对内容根或绝对路径；Api 与执行端必须解析到同一物理目录）</summary>
    public string RootPath { get; set; } = "upload";

    /// <summary>对外访问前缀（含前导斜杠，无尾斜杠）</summary>
    public string PublicBase { get; set; } = "/upload";

    /// <summary>
    /// 通用 OSS 单文件大小上限（字节，默认 20MB）：上传用例统一校验，宿主请求体上限按两者较大值 +1MB 放行。
    /// 与 <see cref="DocumentLibraryOptions.MaxUploadBytes"/> 互不覆盖（不同通道）；属内部调优，需要放宽时用
    /// <c>Oss__MaxFileSize</c> 注入。
    /// </summary>
    public long MaxFileSize { get; set; } = 20 * 1024 * 1024;

    /// <summary>上限的展示文案（控制器与上传用例共用，避免两处各写一遍格式化逻辑）</summary>
    public string MaxFileSizeText => $"{MaxFileSize / 1024d / 1024d:0.#}MB";
}
