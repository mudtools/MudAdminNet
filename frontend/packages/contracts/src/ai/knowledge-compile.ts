/**
 * 知识编译契约（三端唯一类型来源）。
 *
 * 与后端对应关系：
 * - `AiKnowledgeCompileStatus/AiKnowledgeCompileErrorCode`
 *   → `MudAdmin.Api.Contracts.AI`（常量同名同值）
 * - `AiKnowledgeCompileArtifactCounts/StateVo/HealthVo/EnqueueResult/ArtifactsVo`
 *   → `MudAdmin.Api.Contracts.AI.AiKnowledgeCompileContracts`
 *
 * 该文件禁止引入任何运行时依赖：只用 type/interface，供 admin / home / APP
 * 与 `@mud/core/ai`、`@mud/ai/views` 共同引用。
 */

/** 雪花 ID 在全局 JSON 管线中按字符串返回；禁止再按 number 运算 */
export type AiKnowledgeCompileId = string;

/** 编译状态（与后端 `AiKnowledgeCompileStatus` 对齐；与索引状态相互独立） */
export type AiKnowledgeCompileStatus =
  'compiling' | 'failed' | 'pending' | 'ready' | 'skipped';

/** 重编请求接收状态（后端入队结果 status 字段，与文档编译状态机解耦） */
export type AiKnowledgeCompileEnqueueStatus = 'accepted' | 'disabled';

/** 编译错误分类（闭合集合，用于健康面板展示与告警归并） */
export type AiKnowledgeCompileErrorCode =
  | 'budget_exhausted'
  | 'compile_disabled'
  | 'document_not_ready'
  | 'failed'
  | 'graph_skipped'
  | 'lease_expired'
  | 'model_unavailable'
  | 'parse_empty'
  | 'retry_exhausted';

/** 单篇文档的编译产物计数；图谱/本体等为可选产物，缺省 0 */
export interface AiKnowledgeCompileArtifactCounts {
  structureNodes: number;
  pageIndexRows: number;
  wikiEntries: number;
  /** Claim 事实抽取产物条数 */
  claims?: number;
  graphEntities?: number;
  graphRelations?: number;
  ontologyAssertions?: number;
  graphSkipped?: boolean;
  ontologySkipped?: boolean;
  semanticTreeNodes?: number;
}

/** 单篇文档的编译状态行；seq 为字符串输出，前端只做相等比较与展示 */
export interface AiKnowledgeCompileStateVo {
  documentId: AiKnowledgeCompileId;
  fileName: string;
  status: AiKnowledgeCompileStatus;
  artifactDigest?: null | string;
  stage?: null | string;
  errorCode?: AiKnowledgeCompileErrorCode | null | string;
  errorMessage?: null | string;
  counts: AiKnowledgeCompileArtifactCounts;
  requestedSeq: string;
  completedSeq: string;
  targetIndexGeneration: number;
  artifactIndexGeneration: number;
  /** 是否存在已落库的编译产物（可能是旧代次） */
  artifactAvailable: boolean;
  /** 当前目标索引代次是否已编译就绪 */
  targetReady: boolean;
  attemptCount: number;
  nextRetryAtUtc?: null | string;
  leaseUntil?: null | string;
  startedAtUtc?: null | string;
  finishedAtUtc?: null | string;
}

/** 库级编译健康视图；pendingCount 仍为排队与编译中合计，queued/compiling 为细分 */
export interface AiKnowledgeCompileHealthVo {
  knowledgeId: AiKnowledgeCompileId;
  compileEnabled: boolean;
  compileOverridden?: boolean;
  globalCompileEnabled?: boolean;
  /** 参与编译的就绪（Ready）文档数，非库内全部文档数 */
  documentCount: number;
  /** 当前索引代次已编译就绪（TargetReady）的文档数 */
  readyCount: number;
  failedCount: number;
  pendingCount: number;
  queuedCount: number;
  compilingCount: number;
  skippedCount: number;
  details: AiKnowledgeCompileStateVo[];
}

/** 重编入队结果：只表示本次请求是否被接受，编译在后台异步完成 */
export interface AiKnowledgeCompileEnqueueResult {
  accepted: boolean;
  /** 新写入或从非活跃态转为待执行的任务数 */
  acceptedCount: number;
  /** 合并进已有排队/执行中任务的数量 */
  coalescedCount: number;
  status: AiKnowledgeCompileEnqueueStatus;
  message: string;
}

/**
 * 结构树节点（只读派生物）；主键统一字符串输出，避免超出 JS 安全整数。
 * parentId 为 null 表示根节点；treeKind 区分 structural / raptor。
 */
export interface AiKnowledgeCompileStructureNodeVo {
  id: string;
  parentId: null | string;
  nodeType: string;
  title: string;
  level: number;
  orderNo: number;
  path: string;
  pageNo?: null | number;
  summary?: null | string;
  treeKind: string;
}

/** 页码索引行 */
export interface AiKnowledgeCompilePageIndexVo {
  pageNo: number;
  title: string;
  summary?: null | string;
}

/** Wiki 词条行；refId 为章节级结构节点主键字符串 */
export interface AiKnowledgeCompileWikiVo {
  scope: string;
  refId: string;
  title: string;
  summary?: null | string;
  keywords: string[];
}

/** 单篇文档的编译产物聚合视图；未编译返回空集合与当前状态 */
export interface AiKnowledgeCompileArtifactsVo {
  documentId: AiKnowledgeCompileId;
  status: AiKnowledgeCompileStatus;
  counts?: AiKnowledgeCompileArtifactCounts;
  structureNodes: AiKnowledgeCompileStructureNodeVo[];
  pages: AiKnowledgeCompilePageIndexVo[];
  wiki: AiKnowledgeCompileWikiVo[];
  /** 任一分区触顶被截断 */
  truncated: boolean;
  artifactDigest?: null | string;
  artifactIndexGeneration: number;
  /** 产物基于旧索引代次，正在/需要重编 */
  stale: boolean;
  targetReady: boolean;
}
