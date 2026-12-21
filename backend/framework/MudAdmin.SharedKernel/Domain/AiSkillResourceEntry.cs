namespace MudAdmin.SharedKernel.Domain;

/// <summary>技能资源清单条目（只读引用，不注入全文；序列化进 resource_manifest_json，非独立持久化实体）。</summary>
[NonPersistentDomainType]
public sealed record AiSkillResourceEntry(string Path, long Bytes, string? Summary = null);
