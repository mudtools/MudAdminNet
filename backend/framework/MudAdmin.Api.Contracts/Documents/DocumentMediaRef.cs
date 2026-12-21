namespace MudAdmin.Api.Contracts.Documents;

/// <summary>
/// 区域图片载荷：抽取阶段从版面区域裁剪出的 PNG 字节，供索引侧生成缩略图并落 OSS。
/// <para>只服务图形区域；无裁剪图（未渲染/超预算/非 PDF）时为 null，索引侧退化为仅锚点引用。</para>
/// </summary>
public sealed record DocumentSectionMedia(int Width, int Height, byte[] Png);

/// <summary>
/// 多模态媒体引用：把图片锚定到源文档的 UTF-16 字符区间，并携带原图对象与缩略图对象主键。
/// <para>
/// 锚点区间与分段坐标同口径（全文 UTF-16、含头不含尾），召回侧按区间包含关系挂接到候选分段；
/// <see cref="AnchorText"/> 为锚点原文，仅用于展示与排障，不参与坐标契约。
/// </para>
/// </summary>
public sealed record DocumentMediaRef(
    long SourceOssId,
    int Page,
    int StartPosition,
    int EndPosition,
    string AnchorText,
    long? ThumbnailOssId = null);

/// <summary>
/// 媒体引用抽取请求：文档标识 + 生效全文与结构化片段。
/// </summary>
public sealed record DocumentMediaRefRequest(
    long KnowledgeId,
    long DocumentId,
    long SourceOssId,
    string FileName,
    DocumentTextResult Extracted,
    int MaxRefs = 50,
    int ThumbnailMaxEdge = 1_024);

/// <summary>媒体引用抽取结果：引用清单 + 用户可读注记（跳过/失败原因）。</summary>
public sealed record DocumentMediaRefResult(IReadOnlyList<DocumentMediaRef> Refs, string? Note);

/// <summary>
/// 多模态引用端口：把带图片载荷的版面区域转成 chunk 级媒体引用（UTF-16 锚点 + OSS 缩略图）。
/// <para>实现约定：单张图片失败只跳过该图并写注记，不阻断文档索引；调用方取消上抛。</para>
/// </summary>
public interface IMediaRefExtractor
{
    Task<DocumentMediaRefResult> ExtractAsync(DocumentMediaRefRequest request, CancellationToken ct);
}
