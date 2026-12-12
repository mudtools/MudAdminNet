using System.Text.Json;
using System.Text.RegularExpressions;

using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Serialization;
using MudAdmin.SharedKernel.Utils;

namespace MudAdmin.Domain.System;

/// <summary>
/// 文件型技能包（<c>sys_ai_skill_package</c>；PRD-23 §3.5）：
/// ZIP 上传的安全校验产物，注册为 <c>skill_{name}</c> 工具；调用时把 SKILL.md 正文作为工具结果注入。
/// <para>
/// 只允许"提示词指令包 + 只读资源引用"，<b>不支持任意脚本执行</b>；ZIP 字节存 OSS，正文入表。
/// </para>
/// <para>
/// 本类是<b>版本行</b>：同一 <see cref="Name"/> 下每个版本独占一行，行一经创建不再改写（不可变快照）。
/// 管理端「技能包」= Name 聚合，列表取各 Name 的最新版本展示；同名上传同内容幂等返回，不同内容升版新建行。
/// 引用方（<see cref="AgentSkillRef"/>）指向具体行 ID，即发布冻结。
/// </para>
/// <para>
/// <see cref="Version"/> 是业务版本号，不是并发令牌：行不可变、仅新增，没有多人在线编辑同一行的场景，
/// 故不继承 <see cref="ConcurrencyEntity"/>，避免基类 CAS 版本与业务版本同名冲突。
/// </para>
/// </summary>
public sealed class SysAiSkillPackage : LogicalDeleteEntity, IAggregateRoot
{
    public const int MaxNameLength = 100;
    public const int MaxDescriptionLength = 1_000;
    public const int MaxSkillMdChars = 20_000;
    public const int MaxResourceEntryCount = 50;
    public const int MaxResourcePathLength = 500;
    public const int MaxResourceManifestChars = 8_000;
    public const int MaxRemarkLength = 500;

    /// <summary>ZIP SHA-256 十六进制长度（小写）</summary>
    public const int MaxSha256Length = 64;

    /// <summary>SKILL.md 文件名（大小写不敏感）</summary>
    public const string SkillFileName = "SKILL.md";

    private static readonly Regex NamePattern = new(
        "^[a-zA-Z0-9][a-zA-Z0-9._-]*$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly JsonSerializerOptions JsonOptions = JsonDefaults.Storage;

    public long Id { get; set; }

    /// <summary>技能名（唯一；同时是工具名 <c>skill_{name}</c> 的来源）</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>版本号（同一技能内递增）</summary>
    public int Version { get; set; } = 1;

    /// <summary>描述（来自 frontmatter description）</summary>
    public string Description { get; set; } = string.Empty;

    /// <summary>SKILL.md 正文（不可信内容，注入时需包边界标记）</summary>
    public string SkillMd { get; set; } = string.Empty;

    /// <summary>资源清单 JSON（路径 + 字节数 + 摘要；不注入全文）</summary>
    public string? ResourceManifestJson { get; set; }

    /// <summary>ZIP 对象存储 ID</summary>
    public long ZipOssId { get; set; }

    /// <summary>ZIP 字节 SHA-256（十六进制小写；同名上传幂等判定与内容指纹）</summary>
    public string ZipSha256 { get; set; } = string.Empty;

    /// <summary>ZIP 字节数（展示与限额核对）</summary>
    public long ZipSizeBytes { get; set; }

    /// <summary>逻辑删除时间（OSS 字节由回收任务宽限后清理；未删除为 null）</summary>
    public DateTime? DeleteTime { get; set; }

    /// <summary>
    /// 存储回收完成时间。回收任务只挑 <c>recycle_time</c> 为空的墓碑行，处理后写回该列，
    /// 避免同一批已回收行被反复拉取而饿死后续待回收行；对象删除失败不写该列，下一轮重试。
    /// </summary>
    public DateTime? RecycleTime { get; set; }

    /// <summary>状态（0 启用 1 停用；停用即从工具目录消失）</summary>
    public string Status { get; set; } = SystemConstants.Normal;

    /// <summary>备注</summary>
    public string? Remark { get; set; }

    /// <summary>是否启用</summary>
    public bool IsEnabled => Status == SystemConstants.Normal;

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

    /// <summary>创建技能包版本行：校验名称、版本、正文与指纹上限。</summary>
    public static SysAiSkillPackage Create(string? name, int version, string description,
        string skillMd, string? resourceManifestJson, long zipOssId, string zipSha256,
        long zipSizeBytes, string? remark)
    {
        ValidateName(name);
        if (version < 1)
        {
            throw new DomainException("技能包版本必须大于零");
        }
        if (description.Length > MaxDescriptionLength)
        {
            throw new DomainException($"技能描述不能超过 {MaxDescriptionLength} 个字符");
        }
        if (skillMd.Length > MaxSkillMdChars)
        {
            throw new DomainException($"SKILL.md 正文不能超过 {MaxSkillMdChars} 个字符");
        }
        if (resourceManifestJson is not null && resourceManifestJson.Length > MaxResourceManifestChars)
        {
            throw new DomainException($"资源清单不能超过 {MaxResourceManifestChars} 个字符");
        }
        if (zipSha256.Length != MaxSha256Length)
        {
            throw new DomainException("ZIP 内容指纹缺失或不合法");
        }
        if (zipSizeBytes <= 0)
        {
            throw new DomainException("ZIP 字节数必须大于零");
        }
        ValidateTextLengths(remark);

        return new SysAiSkillPackage
        {
            Name = name!.Trim(),
            Version = version,
            Description = description,
            SkillMd = skillMd,
            ResourceManifestJson = string.IsNullOrWhiteSpace(resourceManifestJson) ? null : resourceManifestJson,
            ZipOssId = zipOssId,
            ZipSha256 = zipSha256,
            ZipSizeBytes = zipSizeBytes,
            Remark = remark
        };
    }

    /// <summary>停用 / 启用。</summary>
    public void Disable() => Status = SystemConstants.Disable;
    public void Enable() => Status = SystemConstants.Normal;

    /// <summary>逻辑删除并记录删除时间（OSS 字节由回收任务宽限后清理，不在此处删除）。</summary>
    public void SoftDelete(DateTime utcNow)
    {
        DelFlag = "1";
        DeleteTime = utcNow;
    }

    /// <summary>标记存储已回收（OSS 对象与 <c>sys_oss</c> 记录均已清理）。</summary>
    public void MarkRecycled(DateTime utcNow) => RecycleTime = utcNow;

    /// <summary>
    /// 绑定不变量：同一智能体不能同时引用同一技能名的多个版本。
    /// 运行期工具按 <c>skill_{name}</c> 命名，同名多版本会在工具合并阶段被静默去重，
    /// 导致其中某个版本的正文对模型不可见；必须在绑定入口拒绝。
    /// </summary>
    public static void EnsureSingleVersionPerName(IReadOnlyCollection<SysAiSkillPackage> packages)
    {
        var duplicate = packages
            .GroupBy(package => package.Name, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault(group => group.Count() > 1);
        if (duplicate is not null)
        {
            throw new DomainException(
                $"同一技能不能同时绑定多个版本：{duplicate.Key}（{string.Join("、", duplicate.Select(p => $"v{p.Version}"))}）");
        }
    }

    private static void ValidateName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name) || name!.Length > MaxNameLength || !NamePattern.IsMatch(name))
        {
            throw new DomainException("技能名必须是 1–100 位字母/数字开头，可含 ._- 的字符串");
        }
    }

    private static void ValidateTextLengths(params string?[] values)
    {
        foreach (var value in values)
        {
            if (value is { Length: > MaxRemarkLength })
            {
                throw new DomainException($"备注不能超过 {MaxRemarkLength} 个字符");
            }
        }
    }
}

/// <summary>技能包资源清单条目（只读引用，不注入全文；序列化进 resource_manifest_json，非独立持久化实体）。</summary>
[NonPersistentDomainType]
public sealed record AiSkillResourceEntry(string Path, long Bytes, string? Summary = null);
