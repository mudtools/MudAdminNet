/**
 * 知识编译契约（三端唯一类型来源）。
 *
 * 与后端对应关系：
 * - `AiKnowledgeCompileStatus/AiKnowledgeCompileErrorCodes`
 *   → `MudAdmin.Api.Contracts.Ai`（常量同名同值）
 * - `AiKnowledgeCompileArtifactCounts/StateVo/HealthVo/EnqueueResult`
 *   → `MudAdmin.Api.Contracts.Ai.AiKnowledgeCompileContracts`
 *
 * 该文件禁止引入任何运行时依赖：只用 type/interface，供 admin / home / APP
 * 与 `@mud/core/ai`、`@mud/ai/views` 共同引用。
 */

/** 雪花 ID 在全局 JSON 管线中按字符串返回，同时兼容数字；与其他分文件保持一致的内联联合 */
export type AiKnowledgeCompileId = number | string;

/** 编译状态（与后端 `AiKnowledgeCompileStatus` 对齐；与索引状态相互独立） */
export type AiKnowledgeCompileStatus =
  'compiling' | 'failed' | 'pending' | 'ready' | 'skipped';

/** 编译错误分类（闭合集合，用于健康面板筛选与告警归并） */
export type AiKnowledgeCompileErrorCode =
  | 'budget_exhausted'
  | 'compile_disabled'
  | 'failed'
  | 'model_unavailable'
  | 'parse_empty';

/** 单篇文档的编译产物计数 */
export interface AiKnowledgeCompileArtifactCounts {
  structureNodes: number;
  pageIndexRows: number;
  wikiEntries: number;
  /** Claim 事实抽取产物条数 */
  claims?: number;
}

/** 单篇文档的编译状态行 */
export interface AiKnowledgeCompileStateVo {
  documentId: AiKnowledgeCompileId;
  fileName: string;
  status: AiKnowledgeCompileStatus;
  digest?: null | string;
  stage?: null | string;
  errorCode?: AiKnowledgeCompileErrorCode | null | string;
  errorMessage?: null | string;
  counts: AiKnowledgeCompileArtifactCounts;
  startedAtUtc?: null | string;
  finishedAtUtc?: null | string;
}

/** 库级编译健康视图：汇总状态分布与逐文档明细 */
export interface AiKnowledgeCompileHealthVo {
  knowledgeId: AiKnowledgeCompileId;
  compileEnabled: boolean;
  documentCount: number;
  readyCount: number;
  failedCount: number;
  pendingCount: number;
  skippedCount: number;
  details: AiKnowledgeCompileStateVo[];
}

/** 重编入队结果：只表示请求被接受，编译在后台异步完成 */
export interface AiKnowledgeCompileEnqueueResult {
  accepted: boolean;
  status: AiKnowledgeCompileStatus;
  message: string;
}
