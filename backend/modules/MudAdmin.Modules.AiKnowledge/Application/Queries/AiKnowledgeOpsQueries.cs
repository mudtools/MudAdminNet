using Mediator;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Modules.AiKnowledge.Dtos;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Modules.AiKnowledge.Application.Queries;

/// <summary>
/// 跨库文档队列（只读运维台）：在当前用户可见的知识库范围内分页查看文档处理阶段、
/// 失败原因与 OCR 诊断。可见性必须下推为 SQL 子查询，禁止先物化 ID 集合再过滤。
/// </summary>
public sealed record GetAiKnowledgeOpsDocumentsQuery(
    PageQuery Page,
    string? Keyword,
    long? KnowledgeId,
    string? Status,
    string? VectorSyncStatus,
    string? OcrMode,
    bool OnlyFailed,
    bool OnlyUnreadable,
    string? OcrFailureKind = null) : IQuery<PageResult<AiKnowledgeOpsDocumentVo>>;

/// <summary>召回测试库选择器：按 ReadBit 可见性收窄的知识库清单（含就绪数/停用/模型状态）。</summary>
public sealed record GetAiKnowledgePreviewTargetsQuery : IQuery<IReadOnlyList<AiKnowledgePreviewTargetVo>>;

/// <summary>
/// 跨库队列顶部计数（PRD-23 §4.3）：只统计当前用户可见的知识库范围，
/// 与 <see cref="GetAiKnowledgeOpsDocumentsQuery"/> 共用同一可见性收窄口径。
/// </summary>
public sealed record GetAiKnowledgeOpsSummaryQuery : IQuery<AiKnowledgeOpsSummaryVo>;

/// <summary>
/// 向量删除死信分页（PRD-23 §4.4 Tab 2）：仅列出已死信的墓碑，可见性按 ReadBit 下推，
/// 行级 <c>CanReset</c> 用 EditBit 能力位计算。支持按知识库 / 文件名筛选。
/// </summary>
public sealed record GetAiKnowledgeVectorDeletesQuery(
    PageQuery Page,
    long? KnowledgeId,
    string? Keyword) : IQuery<PageResult<AiKnowledgeVectorDeleteVo>>;

/// <summary>运行期诊断快照（PRD-23 §4.5）：配置口径 + 引擎可用性 + 向量存储健康。</summary>
public sealed record GetAiKnowledgeOpsStatusQuery : IQuery<AiKnowledgeOpsStatusVo>;
