using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.AiKnowledge.Domain;

/// <summary>
/// 人工校对稿：一篇文档一行，同时保存未发布草稿与最近一次已发布的两份稀疏差异页载荷。
/// </summary>
public sealed class AiKnowledgeOcrCorrection : AuditableEntity
{
    /// <summary>哈希列宽（SHA-256 十六进制）。</summary>
    public const int MaxHashLength = 64;

    /// <summary>空载荷占位：无差异页时固定为空数组，保证哈希可比较。</summary>
    public const string EmptyPayload = "[]";

    /// <summary>校对稿主键。</summary>
    public long Id { get; set; }

    /// <summary>所属文档主键。</summary>
    public long DocumentId { get; set; }

    /// <summary>所属知识库主键。</summary>
    public long KnowledgeId { get; set; }

    /// <summary>草稿/发布载荷当前对齐的基线快照主键。</summary>
    public long SnapshotId { get; set; }

    /// <summary>草稿所基于的基线指纹；重跑改变机器基线后据此判断需要合并刷新。</summary>
    public string BaselineHash { get; set; } = "";

    /// <summary>编辑时源文件 SHA256；与当前快照不一致时禁止发布。</summary>
    public string SourceSha256 { get; set; } = "";

    /// <summary>是否启用人工校对参与索引。</summary>
    public bool IsActive { get; set; }

    /// <summary>草稿差异页载荷 JSON；未修改页不存。</summary>
    public string DraftJson { get; set; } = EmptyPayload;

    /// <summary>最近一次发布的差异页载荷 JSON；首次发布前为空。</summary>
    public string? PublishedJson { get; set; }

    /// <summary>已发布载荷规范化序列化的 SHA256。</summary>
    public string? PublishedHash { get; set; }

    /// <summary>用户标记已核对的页码集合（逗号分隔升序）。</summary>
    public string? ReviewedPages { get; set; }

    /// <summary>并发版本号；草稿保存、丢弃、发布与合并刷新均递增。</summary>
    public int? Version { get; set; } = 1;

    /// <summary>新建校对稿并校验标识、哈希与差异页载荷。</summary>
    public static AiKnowledgeOcrCorrection Create(long documentId, long knowledgeId, long snapshotId,
        string baselineHash, string sourceSha256, string? draftJson = null, string? publishedJson = null,
        string? publishedHash = null, string? reviewedPages = null)
    {
        if (documentId <= 0 || knowledgeId <= 0 || snapshotId <= 0)
        {
            throw new DomainException("校对稿标识无效");
        }
        if (string.IsNullOrWhiteSpace(baselineHash) || baselineHash.Length > MaxHashLength)
        {
            throw new DomainException("校对稿基线指纹不能为空且不能超过 64 个字符");
        }
        if (string.IsNullOrWhiteSpace(sourceSha256) || sourceSha256.Length > MaxHashLength)
        {
            throw new DomainException("校对稿源文件哈希不能为空且不能超过 64 个字符");
        }
        return new AiKnowledgeOcrCorrection
        {
            DocumentId = documentId,
            KnowledgeId = knowledgeId,
            SnapshotId = snapshotId,
            BaselineHash = baselineHash.Trim(),
            SourceSha256 = sourceSha256.Trim(),
            IsActive = false,
            DraftJson = NormalizePayload(draftJson),
            PublishedJson = string.IsNullOrWhiteSpace(publishedJson) ? null : publishedJson.Trim(),
            PublishedHash = NormalizeHash(publishedHash),
            ReviewedPages = NormalizePageList(reviewedPages),
            Version = 1
        };
    }

    /// <summary>差异页载荷空白归一到空数组占位。</summary>
    private static string NormalizePayload(string? value)
        => string.IsNullOrWhiteSpace(value) ? EmptyPayload : value.Trim();

    /// <summary>去掉哈希首尾空白并按列宽截断；空白输入返回 <c>null</c>。</summary>
    private static string? NormalizeHash(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }
        var trimmed = value.Trim();
        return trimmed.Length <= MaxHashLength ? trimmed : trimmed[..MaxHashLength];
    }

    /// <summary>页号清单去首尾空白并按列宽截断；空白输入返回 <c>null</c>。</summary>
    private static string? NormalizePageList(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }
        var trimmed = value.Trim();
        return trimmed.Length <= AiKnowledgeDocument.MaxPageListLength
            ? trimmed
            : trimmed[..AiKnowledgeDocument.MaxPageListLength];
    }
}
