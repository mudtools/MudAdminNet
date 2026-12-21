using System.Text.Json;

using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.Api.Contracts.Ai;

/// <summary>
/// 单个附件的媒体元数据：文件名、体积、SHA256 指纹与落库后的 OSS 主键。
/// <see cref="OssId"/> 是删除级联清理的唯一依据（按主键删，不依赖前缀扫描）。
/// </summary>
public sealed record AiKnowledgeAttachmentMeta(
    string FileName,
    long Size,
    string Sha256,
    long OssId,
    string? ContentType = null,
    /// <summary>正文是否已抽取并并入索引；false 表示仅登记引用（开关关闭或解析失败）。</summary>
    bool Indexed = false);

/// <summary>
/// 文档级媒体元数据（<see cref="AiKnowledgeDocument.MediaMetaJson"/> 列）：
/// 邮件/Epub 等容器的附件清单与多模态缩略图对象清单。结构版本化，旧版 JSON 缺字段时按缺省值反序列化。
/// </summary>
public sealed record AiKnowledgeMediaMeta(int SchemaVersion, IReadOnlyList<AiKnowledgeAttachmentMeta> Attachments,
    IReadOnlyList<long>? Thumbnails = null)
{
    /// <summary>当前结构版本：2 增加缩略图对象清单（供删除级联清理）。</summary>
    public const int CurrentSchemaVersion = 2;

    /// <summary>空清单（无附件与缩略图）。</summary>
    public static AiKnowledgeMediaMeta Empty() => new(CurrentSchemaVersion, []);

    /// <summary>合并缩略图对象主键（去重、保序）。</summary>
    public AiKnowledgeMediaMeta WithThumbnails(IEnumerable<long> ossIds)
        => this with { Thumbnails = [.. (Thumbnails ?? []).Concat(ossIds).Distinct()] };

    /// <summary>列宽受控的 JSON 文本；空清单返回 null（列保持 NULL 便于治理端判别）。</summary>
    public string? ToJson()
    {
        if (Attachments.Count == 0 && (Thumbnails is null || Thumbnails.Count == 0))
        {
            return null;
        }
        var json = JsonSerializer.Serialize(this, JsonDefaults.Web);
        // 落库列宽上限 8000：超长说明附件过多，截断保留前若干条即可（删除清理仍可按 ossId 逐个进行）
        return json.Length <= 8_000 ? json : json[..8_000];
    }

    /// <summary>解析落库 JSON；非法内容返回 null（历史行为兼容，不当作失败）。</summary>
    public static AiKnowledgeMediaMeta? FromJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }
        try
        {
            return JsonSerializer.Deserialize<AiKnowledgeMediaMeta>(json, JsonDefaults.Web);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
