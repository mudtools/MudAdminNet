using System.Text.Json;

using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.Domain.System;

/// <summary>技能版本来源。</summary>
public static class AiSkillVersionSources
{
    public const string Upload = "Upload";
    public const string Edit = "Edit";
    public const string Rollback = "Rollback";

    public static bool IsValid(string? value) => value is Upload or Edit or Rollback;
}

/// <summary>
/// 技能版本快照（<c>sys_ai_skill_version</c>）：创建后描述、正文、资源清单、ZIP 指纹与来源均不可改写，
/// 修正内容只能生成新版本；删除为逻辑删除并记录 <c>delete_time</c>，OSS 字节由回收任务宽限后清理。
/// </summary>
public sealed class SysAiSkillVersion : EntityBase
{
    public const int MaxDescriptionLength = 1_000;
    public const int MaxSkillMdChars = 20_000;
    public const int MaxResourceEntryCount = 50;
    public const int MaxResourcePathLength = 500;
    public const int MaxResourceManifestChars = 8_000;
    public const int MaxRemarkLength = 500;
    public const int MaxSha256Length = 64;

    /// <summary>技能元数据 JSON 上限（结构子项上限见 <see cref="AiSkillMetadata"/>）</summary>
    public const int MaxMetadataChars = 8_000;
    public const string SkillFileName = "SKILL.md";

    private static readonly JsonSerializerOptions JsonOptions = JsonDefaults.Storage;

    public long Id { get; set; }

    /// <summary>所属技能资产 ID</summary>
    public long SkillId { get; set; }

    /// <summary>版本号（同一技能内递增）</summary>
    public int VersionNo { get; set; }

    /// <summary>描述（来自 frontmatter description）</summary>
    public string Description { get; set; } = string.Empty;

    /// <summary>SKILL.md 正文（不可信内容，注入时需包边界标记）</summary>
    public string SkillMd { get; set; } = string.Empty;

    /// <summary>资源清单 JSON（路径 + 字节数 + 摘要；不注入全文）</summary>
    public string? ResourceManifestJson { get; set; }

    /// <summary>技能元数据 JSON（frontmatter 可选字段，随快照冻结；旧包为空）</summary>
    public string? MetadataJson { get; set; }

    /// <summary>ZIP 对象存储 ID</summary>
    public long ZipOssId { get; set; }

    /// <summary>ZIP 字节 SHA-256（十六进制小写；同名上传幂等判定与内容指纹）</summary>
    public string ZipSha256 { get; set; } = string.Empty;

    /// <summary>ZIP 字节数（展示与限额核对）</summary>
    public long ZipSizeBytes { get; set; }

    /// <summary>变更说明</summary>
    public string? Remark { get; set; }

    /// <summary>来源：<see cref="AiSkillVersionSources.Upload"/> / Edit / Rollback</summary>
    public string Source { get; set; } = AiSkillVersionSources.Upload;

    public long? CreateDept { get; set; }

    public long? CreateBy { get; set; }

    public DateTime? CreateTime { get; set; }

    public string? DelFlag { get; set; } = "0";

    /// <summary>逻辑删除时间</summary>
    public DateTime? DeleteTime { get; set; }

    /// <summary>存储回收完成时间（回收任务只挑为空的墓碑行）</summary>
    public DateTime? RecycleTime { get; set; }

    /// <summary>解析资源清单（损坏返回空集合）。</summary>
    public IReadOnlyList<AiSkillResourceEntry> GetResources()
    {
        if (string.IsNullOrWhiteSpace(ResourceManifestJson))
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize<List<AiSkillResourceEntry>>(ResourceManifestJson, JsonOptions) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    /// <summary>解析技能元数据（空 / 损坏回落空元数据）。</summary>
    public AiSkillMetadata GetMetadata() => AiSkillMetadata.Deserialize(MetadataJson);

    /// <summary>创建版本快照：校验版本号、文本上限、指纹与来源；元数据非空时同步做结构校验。</summary>
    public static SysAiSkillVersion Create(long skillId, int versionNo, string description, string skillMd,
        string? resourceManifestJson, long zipOssId, string zipSha256, long zipSizeBytes, string? remark,
        string source, string? metadataJson = null)
    {
        if (skillId <= 0)
        {
            throw new DomainException("技能版本必须归属某个技能");
        }
        if (versionNo < 1)
        {
            throw new DomainException("技能版本号必须大于零");
        }
        if (string.IsNullOrWhiteSpace(description))
        {
            throw new DomainException("技能描述不能为空");
        }
        if (description.Length > MaxDescriptionLength)
        {
            throw new DomainException($"技能描述不能超过 {MaxDescriptionLength} 个字符");
        }
        if (string.IsNullOrWhiteSpace(skillMd))
        {
            throw new DomainException("SKILL.md 正文不能为空");
        }
        if (skillMd.Length > MaxSkillMdChars)
        {
            throw new DomainException($"SKILL.md 正文不能超过 {MaxSkillMdChars} 个字符");
        }
        if (resourceManifestJson is not null && resourceManifestJson.Length > MaxResourceManifestChars)
        {
            throw new DomainException($"资源清单不能超过 {MaxResourceManifestChars} 个字符");
        }
        if (metadataJson is not null)
        {
            if (metadataJson.Length > MaxMetadataChars)
            {
                throw new DomainException($"技能元数据不能超过 {MaxMetadataChars} 个字符");
            }
            AiSkillMetadata.Deserialize(metadataJson).EnsureValid();
        }
        if (zipSha256.Length != MaxSha256Length)
        {
            throw new DomainException("ZIP 内容指纹缺失或不合法");
        }
        if (zipSizeBytes <= 0)
        {
            throw new DomainException("ZIP 字节数必须大于零");
        }
        if (!AiSkillVersionSources.IsValid(source))
        {
            throw new DomainException("技能版本来源不合法");
        }
        if (remark is { Length: > MaxRemarkLength })
        {
            throw new DomainException($"备注不能超过 {MaxRemarkLength} 个字符");
        }

        return new SysAiSkillVersion
        {
            SkillId = skillId,
            VersionNo = versionNo,
            Description = description.Trim(),
            SkillMd = skillMd,
            ResourceManifestJson = string.IsNullOrWhiteSpace(resourceManifestJson) ? null : resourceManifestJson,
            MetadataJson = string.IsNullOrWhiteSpace(metadataJson) ? null : metadataJson,
            ZipOssId = zipOssId,
            ZipSha256 = zipSha256,
            ZipSizeBytes = zipSizeBytes,
            Remark = string.IsNullOrWhiteSpace(remark) ? null : remark.Trim(),
            Source = source
        };
    }

    public void SoftDelete(DateTime utcNow)
    {
        DelFlag = "1";
        DeleteTime = utcNow;
    }

    public void MarkRecycled(DateTime utcNow) => RecycleTime = utcNow;

    /// <summary>绑定不变量：同一智能体不能同时引用同一技能的多个版本（按技能 ID 判重）。</summary>
    public static void EnsureSingleVersionPerSkill(IReadOnlyCollection<SysAiSkillVersion> versions)
    {
        var duplicate = versions
            .GroupBy(version => version.SkillId)
            .FirstOrDefault(group => group.Count() > 1);
        if (duplicate is not null)
        {
            throw new DomainException(
                $"同一技能不能同时绑定多个版本：技能 #{duplicate.Key}（{string.Join("、", duplicate.Select(v => $"v{v.VersionNo}"))}）");
        }
    }

}

/// <summary>技能资源清单条目（只读引用，不注入全文；序列化进 resource_manifest_json，非独立持久化实体）。</summary>
[NonPersistentDomainType]
public sealed record AiSkillResourceEntry(string Path, long Bytes, string? Summary = null);
