/**
 * AI 运行记录中心共享契约（三端唯一类型来源）。
 *
 * 与后端对应关系：
 * - `AiChatSessionOpsFilter/Item/Detail` → `MudAdmin.Api.Contracts.AI`（GET /ai/session/ops/page、/ai/session/ops/{sessionId}）
 * - `AiWorkflowRunOpsFilter/Item` → `MudAdmin.Api.Contracts.AI`（GET /ai/orchestration/runs/ops/page）
 * - `AiEvalRunOpsFilter/Item` → `MudAdmin.Modules.AiOrchestration.Dtos`（GET /ai/orchestration/eval/runs/ops/page）
 *
 * 该文件禁止引入任何运行时依赖：只用 type/interface。雪花 ID 在全局 JSON 管线中
 * 按字符串返回，这里保持内联联合，避免子路径产物耦合。
 */

/** 运行记录中心主键（雪花 ID，按字符串口径）。 */
export type AiRunRecordId = number | string;

/** 对话记录运维筛选条件（时间区间为半开 [beginUtc, endExclusiveUtc)，按最后活跃时刻过滤）。 */
export interface AiChatSessionOpsFilter {
  /** 模糊匹配会话标题、会话标识与归属用户账号 / 昵称 */
  keyword?: null | string;
  agentId?: AiRunRecordId | null;
  beginUtc?: null | string;
  endExclusiveUtc?: null | string;
  pageNum?: number;
  pageSize?: number;
}

/** 对话记录运维列表项：跨用户会话（不含子智能体链路与自动任务运行会话）。 */
export interface AiChatSessionOpsItem {
  sessionId: string;
  title: string;
  userId: AiRunRecordId;
  userName?: null | string;
  userNickName?: null | string;
  modelKey: string;
  agentId?: AiRunRecordId | null;
  agentVersionId?: AiRunRecordId | null;
  scopeKind: string;
  scopeId: AiRunRecordId;
  turnCount: number;
  inputTokens: number;
  outputTokens: number;
  lastMessageAt: string;
  createTime?: null | string;
}

/** 会话详情中的单条轮次消息（与后端 AiSessionTurnItem 同名同义，只保留展示所需字段）。 */
export interface AiChatSessionOpsTurn {
  seq: number;
  role: string;
  content: string;
  modelKey?: null | string;
  degradedFrom?: null | string;
  createTime: string;
  reasoningContent?: null | string;
  inputTokens?: number;
  outputTokens?: number;
  durationMs?: number;
}

/** 对话记录运维详情：会话头部 + 当前上下文代际的轮次消息（只读）。 */
export interface AiChatSessionOpsDetail extends AiChatSessionOpsItem {
  turns: AiChatSessionOpsTurn[];
  hasMore: boolean;
}

/** 编排图运行运维筛选条件（时间区间按运行触发时刻过滤）。 */
export interface AiWorkflowRunOpsFilter {
  /** chat 交互对话 / automation 自动任务 */
  source?: null | string;
  status?: null | string;
  agentId?: AiRunRecordId | null;
  jobId?: AiRunRecordId | null;
  beginUtc?: null | string;
  endExclusiveUtc?: null | string;
  pageNum?: number;
  pageSize?: number;
}

/** 编排图运行运维列表项：交互与自动来源统一展示的图运行全量视图。 */
export interface AiWorkflowRunOpsItem {
  runId: AiRunRecordId;
  runKey: string;
  source: string;
  agentId: number | string;
  agentVersionId: number | string;
  orchestrationMode: string;
  status: string;
  currentNodeId?: null | string;
  usedNodes: number;
  budgetNodes: number;
  usedTokens: number;
  budgetTokens: number;
  jobId?: null | number | string;
  sessionId?: null | string;
  errorCode?: null | string;
  errorMessage?: null | string;
  startedAt?: null | string;
  finishedAt?: null | string;
  createTime?: null | string;
  forkedFromCheckpointId?: null | number | string;
}

/** 评测运行运维筛选条件（时间区间按运行触发时刻过滤）。 */
export interface AiEvalRunOpsFilter {
  status?: null | string;
  evalSetId?: AiRunRecordId | null;
  beginUtc?: null | string;
  endExclusiveUtc?: null | string;
  pageNum?: number;
  pageSize?: number;
}

/** 评测运行运维列表项：不携带回归报告正文，报告按需经运行详情端点读取。 */
export interface AiEvalRunOpsItem {
  runId: AiRunRecordId;
  evalSetId: AiRunRecordId;
  evalSetName: string;
  strategyLabel: string;
  status: string;
  totalCases: number;
  passedCases: number;
  avgScore: number;
  errorCode?: null | string;
  errorMessage?: null | string;
  startedAt?: null | string;
  finishedAt?: null | string;
  createTime?: null | string;
}
