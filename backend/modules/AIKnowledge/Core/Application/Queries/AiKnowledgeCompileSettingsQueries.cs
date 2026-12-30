using MudAdmin.Api.Contracts.AI;

namespace MudAdmin.Modules.AiKnowledge.Application.Queries;

/// <summary>编译设置读取：图谱/本体开关返回解析后的有效值（库级覆盖 &gt; 全局默认）。</summary>
public sealed record GetAiKnowledgeCompileSettingsQuery(long KnowledgeId)
    : IQuery<AiKnowledgeCompileSettingsVo>;

/// <summary>编译健康读取：库内就绪文档的编译状态分布与失败明细，供管理端编译面板轮询。</summary>
public sealed record GetAiKnowledgeCompileHealthQuery(long KnowledgeId, long? DocumentId)
    : IQuery<AiKnowledgeCompileHealthVo>;

/// <summary>图谱摘要读取：产物规模、就绪概况与抽取降级计数（运维最小面）。</summary>
public sealed record GetAiKnowledgeGraphSummaryQuery(long KnowledgeId) : IQuery<AiKnowledgeGraphSummaryVo>;

/// <summary>编译产物读取：单篇文档的结构树 / 页索引 / Wiki 词条聚合，供管理端下钻核验。</summary>
public sealed record GetAiKnowledgeCompileArtifactsQuery(long KnowledgeId, long DocumentId)
    : IQuery<AiKnowledgeCompileArtifactsVo>;
