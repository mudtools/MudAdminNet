using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.AiKnowledge.Domain;

/// <summary>
/// OCR 机器抽取基线快照：一篇文档一行，保存行编辑与跳 OCR 重放所需的全部原始材料。
/// </summary>
public sealed class AiKnowledgeOcrSnapshot : AuditableEntity
{
    /// <summary>哈希列宽（SHA-256 十六进制）。</summary>
    public const int MaxHashLength = 64;

    /// <summary>OCR 模型/限额指纹列宽。</summary>
    public const int MaxProfileDigestLength = 128;

    /// <summary>解析档位列宽。</summary>
    public const int MaxProfileLength = 16;

    /// <summary>快照主键。</summary>
    public long Id { get; set; }

    /// <summary>所属文档主键。</summary>
    public long DocumentId { get; set; }

    /// <summary>所属知识库主键。</summary>
    public long KnowledgeId { get; set; }

    /// <summary>抽取时源文件对象存储主键。</summary>
    public long SourceOssId { get; set; }

    /// <summary>抽取时文件字节 SHA256；判断源文件是否变化的唯一依据。</summary>
    public string SourceSha256 { get; set; } = "";

    /// <summary>实际生效解析档（local/mineru/docling）。</summary>
    public string ParseProfile { get; set; } = "";

    /// <summary>抽取 OCR 档位。</summary>
    public string OcrMode { get; set; } = "";

    /// <summary>抽取流水线版本。</summary>
    public int ExtractionVersion { get; set; }

    /// <summary>OCR 引擎/限额指纹；无诊断信息时为空。</summary>
    public string? OcrProfileDigest { get; set; }

    /// <summary>PDF 总页数（含无文本页）。</summary>
    public int PageCount { get; set; }

    /// <summary>基线可编辑行总数。</summary>
    public int LineCount { get; set; }

    /// <summary>规范化 pages_json + groups_json 的 SHA256。</summary>
    public string BaselineHash { get; set; } = "";

    /// <summary>页几何数组 JSON：页码与显示 pt 尺寸。</summary>
    public string PagesJson { get; set; } = "";

    /// <summary>基线 Section 组与组内行 JSON。</summary>
    public string GroupsJson { get; set; } = "";

    /// <summary>抽取阶段媒体引用 JSON；供跳 OCR 重放时重映射区间。</summary>
    public string? MediaRefsJson { get; set; }

    /// <summary>基线 Section 元数据与只读内容 JSON；供重建完整 DocumentSection。</summary>
    public string? SectionPropsJson { get; set; }

    /// <summary>并发版本号。</summary>
    public int? Version { get; set; } = 1;

    /// <summary>新建基线快照并校验标识、哈希与行载荷。</summary>
    public static AiKnowledgeOcrSnapshot Create(long documentId, long knowledgeId, long sourceOssId,
        string sourceSha256, string parseProfile, string ocrMode, int extractionVersion,
        string pagesJson, string groupsJson, string baselineHash, int pageCount, int lineCount,
        string? ocrProfileDigest = null, string? mediaRefsJson = null, string? sectionPropsJson = null)
    {
        if (documentId <= 0 || knowledgeId <= 0 || sourceOssId <= 0)
        {
            throw new DomainException("基线快照标识无效");
        }
        if (string.IsNullOrWhiteSpace(sourceSha256) || sourceSha256.Length > MaxHashLength)
        {
            throw new DomainException("基线快照源文件哈希不能为空且不能超过 64 个字符");
        }
        if (string.IsNullOrWhiteSpace(parseProfile))
        {
            throw new DomainException("基线快照解析档位不能为空");
        }
        if (string.IsNullOrWhiteSpace(ocrMode))
        {
            throw new DomainException("基线快照 OCR 档位不能为空");
        }
        if (extractionVersion < 1)
        {
            throw new DomainException("基线快照抽取版本无效");
        }
        if (pageCount < 0 || lineCount < 0)
        {
            throw new DomainException("基线快照页数或行数不能为负数");
        }
        if (string.IsNullOrWhiteSpace(baselineHash) || baselineHash.Length > MaxHashLength)
        {
            throw new DomainException("基线快照指纹不能为空且不能超过 64 个字符");
        }
        if (string.IsNullOrWhiteSpace(pagesJson) || string.IsNullOrWhiteSpace(groupsJson))
        {
            throw new DomainException("基线快照页几何与行组载荷不能为空");
        }
        return new AiKnowledgeOcrSnapshot
        {
            DocumentId = documentId,
            KnowledgeId = knowledgeId,
            SourceOssId = sourceOssId,
            SourceSha256 = sourceSha256.Trim(),
            ParseProfile = parseProfile.Trim(),
            OcrMode = ocrMode.Trim(),
            ExtractionVersion = extractionVersion,
            OcrProfileDigest = NormalizeText(ocrProfileDigest, MaxProfileDigestLength),
            PageCount = pageCount,
            LineCount = lineCount,
            BaselineHash = baselineHash.Trim(),
            PagesJson = pagesJson,
            GroupsJson = groupsJson,
            MediaRefsJson = NormalizeOptionalJson(mediaRefsJson),
            SectionPropsJson = NormalizeOptionalJson(sectionPropsJson),
            Version = 1
        };
    }

    /// <summary>去掉首尾空白并按列宽截断；空白输入返回 <c>null</c>。</summary>
    private static string? NormalizeText(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }
        var trimmed = value.Trim();
        return trimmed.Length <= maxLength ? trimmed : trimmed[..maxLength];
    }

    /// <summary>JSON 载荷仅去首尾空白，空白视为未提供。</summary>
    private static string? NormalizeOptionalJson(string? value)
        => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
