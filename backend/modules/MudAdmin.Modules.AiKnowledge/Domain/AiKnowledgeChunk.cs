using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.AiKnowledge.Domain;

public sealed class AiKnowledgeChunk : AuditableEntity
{
    public long Id { get; set; }
    public long DocumentId { get; set; }
    public long KnowledgeId { get; set; }
    public int ChunkNo { get; set; }
    public int IndexGeneration { get; set; } = 1;
    public long? VectorTargetId { get; set; }
    public string Content { get; set; } = "";
    public int TokenCount { get; set; }
    public byte[] Vector { get; set; } = [];
    public int? Version { get; set; } = 1;

    public static AiKnowledgeChunk Create(long documentId, long knowledgeId, int chunkNo,
        string content, int tokenCount, byte[] vector, int indexGeneration = 1, long? vectorTargetId = null)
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
        return new AiKnowledgeChunk
        {
            DocumentId = documentId,
            KnowledgeId = knowledgeId,
            ChunkNo = chunkNo,
            IndexGeneration = indexGeneration,
            VectorTargetId = vectorTargetId,
            Content = content,
            TokenCount = tokenCount,
            Vector = vector,
            Version = 1
        };
    }
}
