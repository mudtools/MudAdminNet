using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Modules.AiKnowledge.Domain;

public sealed class AiKnowledgeVectorTarget : AuditableEntity
{
    public long Id { get; set; }
    public long KnowledgeId { get; set; }
    public long DocumentId { get; set; }
    public int IndexGeneration { get; set; }
    public int Attempts { get; set; }
    public string Provider { get; set; } = "";
    public string CollectionName { get; set; } = "";
    public int Dimension { get; set; }
    public string EmbeddingModelKey { get; set; } = "";
}
