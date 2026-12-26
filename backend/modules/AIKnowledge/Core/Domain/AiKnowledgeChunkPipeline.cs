using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.AiKnowledge.Domain;

/// <summary>
/// 切块管线版本：库级可选配置快照（template=既有预设固化，dsl=白名单算子序列）。
/// <para>
/// 绑定后该快照是切块的唯一生效来源，库级 <c>ChunkTargetChars/Overlap/Preset/...</c> 不再参与 digest 与切块；
/// 版本递增必须触发全库重建。DSL 解释器只接受闭集算子，见 <c>AiKnowledgeChunkPipelineDsl</c>。
/// </para>
/// </summary>
public sealed class AiKnowledgeChunkPipeline : ConcurrencyEntity
{
    /// <summary>管线名称最大长度。</summary>
    public const int MaxNameLength = 100;

    /// <summary>模板种类：由既有预设一键固化。</summary>
    public const string KindTemplate = "template";

    /// <summary>DSL 种类：白名单算子序列。</summary>
    public const string KindDsl = "dsl";

    /// <summary>模板快照 JSON 列宽。</summary>
    public const int MaxSnapshotLength = 8_000;

    /// <summary>DSL JSON 列宽。</summary>
    public const int MaxDslLength = 8_000;

    /// <summary>哈希列宽（SHA-256 十六进制）。</summary>
    public const int MaxHashLength = 64;

    /// <summary>管线主键（同时作为 <c>ai_knowledge.active_pipeline_version_id</c> 指向的版本）。</summary>
    public long Id { get; set; }

    /// <summary>所属知识库主键。</summary>
    public long KnowledgeId { get; set; }

    /// <summary>管线名称。</summary>
    public string Name { get; set; } = "";

    /// <summary>种类：<see cref="KindTemplate"/> / <see cref="KindDsl"/>。</summary>
    public string Kind { get; set; } = KindTemplate;

    /// <summary>模板快照 JSON（kind=template 时必填；记录预设与调参，保证可复现）。</summary>
    public string? TemplateSnapshotJson { get; set; }

    /// <summary>DSL JSON（kind=dsl 时必填；保存原串，执行前经静态校验）。</summary>
    public string? DslJson { get; set; }

    /// <summary>管线版本号（同一库内递增，从 1 开始；递增即改变分段结构，必须整库重建）。</summary>
    public int PipelineVersion { get; set; } = 1;

    /// <summary>启用态：同一库最多一个启用版本参与绑定。</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>规范化 DSL/模板快照的 SHA-256，用于 digest 与「生效来源」展示。</summary>
    public string PipelineHash { get; set; } = "";

    /// <summary>新建管线版本；校验名称、种类与载荷一致性。</summary>
    public static AiKnowledgeChunkPipeline Create(long knowledgeId, string name, string kind,
        string? templateSnapshotJson, string? dslJson, int pipelineVersion, string pipelineHash)
    {
        if (knowledgeId <= 0)
        {
            throw new DomainException("切块管线必须归属知识库");
        }
        if (string.IsNullOrWhiteSpace(name) || name.Trim().Length > MaxNameLength)
        {
            throw new DomainException($"切块管线名称不能为空且不能超过 {MaxNameLength} 个字符");
        }
        var normalizedKind = kind?.Trim().ToLowerInvariant();
        if (normalizedKind is not (KindTemplate or KindDsl))
        {
            throw new DomainException($"未知的切块管线种类：{kind}");
        }
        if (pipelineVersion < 1)
        {
            throw new DomainException("切块管线版本号必须从 1 开始");
        }
        var snapshot = templateSnapshotJson?.Trim();
        var dsl = dslJson?.Trim();
        if (normalizedKind == KindTemplate && string.IsNullOrEmpty(snapshot))
        {
            throw new DomainException("模板类切块管线必须携带模板快照");
        }
        if (normalizedKind == KindDsl)
        {
            if (string.IsNullOrEmpty(dsl))
            {
                throw new DomainException("DSL 类切块管线必须携带 DSL 定义");
            }
            if (snapshot is not null)
            {
                throw new DomainException("DSL 类切块管线不得同时携带模板快照");
            }
        }
        if (snapshot is { Length: > MaxSnapshotLength })
        {
            throw new DomainException($"模板快照不能超过 {MaxSnapshotLength} 个字符");
        }
        if (dsl is { Length: > MaxDslLength })
        {
            throw new DomainException($"DSL 定义不能超过 {MaxDslLength} 个字符");
        }
        if (string.IsNullOrWhiteSpace(pipelineHash) || pipelineHash.Length > MaxHashLength)
        {
            throw new DomainException("切块管线哈希缺失或超长");
        }
        return new AiKnowledgeChunkPipeline
        {
            KnowledgeId = knowledgeId,
            Name = name.Trim(),
            Kind = normalizedKind,
            TemplateSnapshotJson = snapshot,
            DslJson = dsl,
            PipelineVersion = pipelineVersion,
            Enabled = true,
            PipelineHash = pipelineHash.ToLowerInvariant()
        };
    }

    /// <summary>启停切换；同一库的启用态唯一性由绑定入口保证。</summary>
    public void SetEnabled(bool enabled) => Enabled = enabled;
}
