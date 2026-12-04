using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.AiKnowledge.Domain;

public sealed class AiKnowledgeChunk : AuditableEntity
{
    /// <summary>
    /// 前缀列宽。面包屑链 + 重叠片段在极端文档下可能超过 512，
    /// 而截断会破坏"Content == PrefixText + 正文区间"的不变量，故放宽到 1024。
    /// </summary>
    public const int MaxPrefixLength = 1024;

    public long Id { get; set; }
    public long DocumentId { get; set; }
    public long KnowledgeId { get; set; }
    public int ChunkNo { get; set; }
    public int IndexGeneration { get; set; } = 1;
    public long? VectorTargetId { get; set; }

    /// <summary>完整喂养文本（= <see cref="PrefixText"/> + 正文区间切片），embedding 与上下文都用它。</summary>
    public string Content { get; set; } = "";

    /// <summary>前缀原文（标题面包屑 / 重叠片段）；为空表示 <see cref="Content"/> 就是正文本身。</summary>
    public string PrefixText { get; set; } = "";

    public int TokenCount { get; set; }
    public byte[] Vector { get; set; } = [];

    /// <summary>块在源文本中的起始字符偏移（含）；结构化分块同样回链全文坐标。</summary>
    public int StartPosition { get; set; }

    /// <summary>块在源文本中的结束字符偏移（不含）。</summary>
    public int EndPosition { get; set; }

    /// <summary>所属标题（P2 结构化解析前为空）。</summary>
    public string? Heading { get; set; }

    /// <summary>所属页码（分页格式；无分页概念时为空）。</summary>
    public int? Page { get; set; }

    /// <summary>父子分块时本块所属父块正文（检索时喂养更大上下文）；非父子模式为空。</summary>
    public string? ParentContent { get; set; }

    public int? Version { get; set; } = 1;

    public static AiKnowledgeChunk Create(long documentId, long knowledgeId, int chunkNo,
        string content, int tokenCount, byte[] vector, int indexGeneration = 1, long? vectorTargetId = null,
        int startPosition = 0, int endPosition = 0, string? heading = null, int? page = null,
        string? parentContent = null, string prefixText = "")
    {
        if (documentId <= 0 || knowledgeId <= 0 || chunkNo < 1 || indexGeneration < 1)
        {
            throw new DomainException("知识分段标识无效");
        }
        if (string.IsNullOrWhiteSpace(content))
        {
            throw new DomainException("知识分段正文不能为空");
        }
        if (tokenCount < 0 || vector.Length == 0 || vector.Length % sizeof(float) != 0)
        {
            throw new DomainException("知识分段向量或令牌数无效");
        }
        if (startPosition < 0 || endPosition < startPosition)
        {
            throw new DomainException("知识分段位置区间无效");
        }
        return new AiKnowledgeChunk
        {
            DocumentId = documentId,
            KnowledgeId = knowledgeId,
            ChunkNo = chunkNo,
            IndexGeneration = indexGeneration,
            VectorTargetId = vectorTargetId,
            Content = content,
            PrefixText = prefixText ?? "",
            TokenCount = tokenCount,
            Vector = vector,
            StartPosition = startPosition,
            EndPosition = endPosition,
            Heading = heading,
            Page = page,
            ParentContent = parentContent,
            Version = 1
        };
    }
}
