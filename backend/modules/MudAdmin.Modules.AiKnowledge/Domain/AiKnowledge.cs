using MudAdmin.Api.Contracts.Ai;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.AiKnowledge.Domain;

public sealed class AiKnowledge : ConcurrencyEntity, IAggregateRoot
{
    public const int MaxNameLength = 100;
    public const int MaxDescriptionLength = 500;
    public const int MaxModelKeyLength = 100;

    public long Id { get; set; }
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    public string EmbeddingModelKey { get; set; } = "";
    public string Status { get; set; } = AiKnowledgeStatus.Enabled;
    public long OwnerId { get; set; }

    public static AiKnowledge Create(string name, string? description, string embeddingModelKey, long ownerId)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Trim().Length > MaxNameLength)
        {
            throw new DomainException($"知识库名称不能为空且不能超过 {MaxNameLength} 个字符");
        }
        if (description is { Length: > MaxDescriptionLength })
        {
            throw new DomainException($"知识库描述不能超过 {MaxDescriptionLength} 个字符");
        }
        if (string.IsNullOrWhiteSpace(embeddingModelKey) || embeddingModelKey.Trim().Length > MaxModelKeyLength)
        {
            throw new DomainException("请选择有效的 Embedding 模型");
        }
        return new AiKnowledge
        {
            Name = name.Trim(),
            Description = description,
            EmbeddingModelKey = embeddingModelKey.Trim(),
            OwnerId = ownerId,
            Version = 1
        };
    }

    public void UpdateDetails(string name, string? description)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Trim().Length > MaxNameLength)
        {
            throw new DomainException($"知识库名称不能为空且不能超过 {MaxNameLength} 个字符");
        }
        if (description is { Length: > MaxDescriptionLength })
        {
            throw new DomainException($"知识库描述不能超过 {MaxDescriptionLength} 个字符");
        }
        Name = name.Trim();
        Description = description;
    }

    public void ChangeEmbeddingModel(string embeddingModelKey)
    {
        if (string.IsNullOrWhiteSpace(embeddingModelKey) || embeddingModelKey.Trim().Length > MaxModelKeyLength)
        {
            throw new DomainException("请选择有效的 Embedding 模型");
        }
        EmbeddingModelKey = embeddingModelKey.Trim();
    }

    public void Disable() => Status = AiKnowledgeStatus.Disabled;

    public void Enable() => Status = AiKnowledgeStatus.Enabled;
}
