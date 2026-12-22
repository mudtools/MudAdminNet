/**
 * AI 智能体自动运行记录契约（三端唯一类型来源）。
 *
 * 与后端对应关系：
 * - `AiAgentRunListItem/AiAgentRunDetails/AiAgentRunListFilter` → `MudAdmin.Api.Contracts.Ai.AiAgentRunContracts`
 * - 状态 / 投递状态 / 身份模式常量与 `SysAiAgentRun` 同名同值
 *
 * 该文件禁止引入任何运行时依赖：只用 type/interface。
 */

/**
 * 雪花 ID 在全局 JSON 管线中按字符串返回，同时兼容测试或旧端点中的数字。
 * 这里保持内联联合而不是引用 `./index.js` 的 `AiChatId`：分文件后交叉引用会
 * 让 `@mud/contracts/ai` 子路径产生产物耦合，违背「单文件零依赖」约定。
 */
export type AiAgentRunId = number | string;

/** 运行状态（与后端 `SysAiAgentRun.Status*` 对齐；终态不可逆） */
export type AiAgentRunStatus =
  | 'Cancelled'
  | 'Failed'
  | 'Interrupted'
  | 'NeedsAttention'
  | 'Pending'
  | 'Running'
  | 'Succeeded';

/** 投递状态（与后端 `SysAiAgentRun.Delivery*` 对齐；投递失败不改运行终态） */
export type AiAgentRunDeliveryStatus =
  'Delivered' | 'Failed' | 'Pending' | 'Skipped';

/** 运行身份模式（与后端 `SysAiAgentRun.Identity*` 对齐） */
export type AiAgentRunIdentity = 'creator' | 'system';

/** 运行记录列表项：列表页一行所需的最小集合（不含完整错误信息与结果摘要）。 */
export interface AiAgentRunListItem {
  id: AiAgentRunId;
  /** 幂等键：{jobId}:{fireTimeUtc:yyyyMMddHHmmss}，补跑冲突时追加 -m{n} */
  runKey: string;
  jobId: AiAgentRunId;
  jobName: string;
  status: AiAgentRunStatus | string;
  runIdentity: AiAgentRunIdentity | string;
  ownerUserId: AiAgentRunId;
  attempts: number;
  usedTurns: number;
  maxTurns: number;
  usedTokens: number;
  /** token 预算，0 表示不限 */
  budgetTokens: number;
  errorCode?: null | string;
  startedAt?: null | string;
  finishedAt?: null | string;
  deliveryStatus: AiAgentRunDeliveryStatus | string;
  createTime?: null | string;
}

/** 运行记录筛选条件（管理端列表）；时间区间为半开 [beginUtc, endExclusiveUtc)。 */
export interface AiAgentRunListFilter {
  jobId?: AiAgentRunId | null;
  status?: AiAgentRunStatus | null | string;
  ownerUserId?: AiAgentRunId | null;
  beginUtc?: null | string;
  endExclusiveUtc?: null | string;
  pageNum: number;
  pageSize: number;
}

/** 运行记录详情快照：在列表项基础上补齐预算、错误与结果摘要，供详情弹窗渲染。 */
export interface AiAgentRunDetails extends AiAgentRunListItem {
  executedUserId: AiAgentRunId;
  sessionId: string;
  agentId?: AiAgentRunId | null;
  agentVersionId?: AiAgentRunId | null;
  errorMessage?: null | string;
  resultSummary?: null | string;
  /** 本轮工具调用轨迹（非流式响应无逐调用计时，durationMs 可能为空） */
  toolCalls?: AiToolCallTrace[] | null;
}

/**
 * 单次工具调用轨迹（自动运行写入 sys_ai_agent_run.tool_calls_json）：
 * 只保留工具键与截断后的结果摘要，不复制完整入参正文。
 */
export interface AiToolCallTrace {
  name: string;
  resultSummary?: null | string;
  durationMs?: null | number;
}

/** 提案轨迹项（运行详情「提案」区）；参数正文仍在工具动作表，此处只读展示。 */
export interface AiAgentRunProposalItem {
  id: AiAgentRunId;
  toolKey: string;
  status: string;
  expireTime: string;
  createTime: string;
}

/**
 * 轨迹轮次的最小展示集合：与会话页 `AiSessionTurnItem` 字段同名同义，
 * 单独声明避免子路径产物反向依赖 `./index.js`。
 */
export interface AiAgentRunTrailTurn {
  seq: number;
  role: string;
  content: string;
  modelKey?: null | string;
  degradedFrom?: null | string;
  createTime: string;
}

/** 运行轨迹（GET /ai/agent-run/{id}/trail）：可按 agentVersionId 回溯的完整快照。 */
export interface AiAgentRunTrailResult {
  id: AiAgentRunId;
  runKey: string;
  jobId: AiAgentRunId;
  jobName: string;
  status: AiAgentRunStatus | string;
  ownerUserId: AiAgentRunId;
  executedUserId: AiAgentRunId;
  sessionId: string;
  agentId?: AiAgentRunId | null;
  agentVersionId?: AiAgentRunId | null;
  usedTurns: number;
  maxTurns: number;
  usedTokens: number;
  budgetTokens: number;
  toolCalls: AiToolCallTrace[];
  /** 检索轮次：search_knowledge 调用次数；精读/列举/大纲不计轮次（由 toolCalls 聚合） */
  retrievalRounds: number;
  /** 检索工具调用明细（每次工具名 + 耗时摘要），按调用顺序 */
  retrievalToolCalls: AiToolCallTrace[];
  turns: AiAgentRunTrailTurn[];
  proposals: AiAgentRunProposalItem[];
}
