using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Domain.System;

namespace MudAdmin.Application.System;

/// <summary>技能元数据在领域记录与对外 DTO 之间的映射（Contracts 不引用 Domain，映射只能在应用层）。</summary>
public static class AiSkillMetadataMapper
{
    public static AiSkillMetadataDto ToDto(AiSkillMetadata metadata) => new(
        metadata.Version,
        metadata.Tags,
        metadata.Intents,
        metadata.Priority,
        metadata.BoundTools,
        metadata.RequiredPermissions,
        metadata.McpServerIds,
        metadata.Variables);

    public static AiSkillMetadata ToDomain(AiSkillMetadataDto? dto)
        => dto is null
            ? AiSkillMetadata.Empty
            : new AiSkillMetadata
            {
                Version = dto.Version,
                Tags = dto.Tags ?? [],
                Intents = dto.Intents ?? [],
                Priority = dto.Priority,
                BoundTools = dto.BoundTools ?? [],
                RequiredPermissions = dto.RequiredPermissions ?? [],
                McpServerIds = dto.McpServerIds ?? [],
                Variables = dto.Variables ?? []
            };
}
