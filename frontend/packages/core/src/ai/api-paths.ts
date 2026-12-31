import type { AiChatId, AiPushTurnId } from '@mud/contracts/ai';

export enum AiApiPath {
  Attachment = '/ai/attachment',
  /** AI 对话非流式入口；运行态控制子路径共用该前缀 */
  Chat = '/ai/chat',
  Config = '/ai/config',
  Consent = '/ai/consent',
  /** 管理端回答反馈分析（ai:usage:list） */
  FeedbackList = '/ai/feedback/list',
  FeedbackOverview = '/ai/feedback/overview',
  /** 编排运行时间线、挂起快照、显式恢复与 Push 运行态（纠偏 / 分级停止 / 状态查询） */
  OrchestrationRuns = '/ai/orchestration/runs',
  Preference = '/ai/preference',
  /** 我的额度：当前会话绑定模型下的生效上限与今日已用量 */
  QuotaMy = '/ai/quota/my',
  Session = '/ai/session',
  /** 提议 + 确认：工具动作确认/取消 */
  ToolAction = '/ai/tool/action',
}

/** 单条助手回答反馈的写入路径（会话归属校验在服务端）。 */
export function aiTurnFeedbackPath(sessionId: string, seq: number): string {
  return `${AiApiPath.Session}/${encodeURIComponent(sessionId)}/turns/${seq}/feedback`;
}

/**
 * Push 运行端点子路径：runId 是雪花 ID，统一字符串化并编码，避免前端精度丢失。
 * action 为 preempt / stop / state，与后端 `/ai/orchestration/runs/{runId}` 组一一对应。
 */
export function aiPushRunPath(
  runId: AiPushTurnId,
  action: 'preempt' | 'state' | 'stop',
): string {
  return `${AiApiPath.OrchestrationRuns}/${encodeURIComponent(String(runId))}/${action}`;
}

/**
 * 交互对话运行态控制路径：`/ai/chat/{runId}/stop` 与 `/input`。
 * runId 为雪花 ID，统一字符串化并编码，避免前端精度丢失。
 */
export function aiChatRunControlPath(
  runId: AiChatId,
  action: 'input' | 'stop',
): string {
  return `${AiApiPath.Chat}/${encodeURIComponent(String(runId))}/${action}`;
}

/** 交互运行快照查询：`/ai/chat/runs/{runId}`（断线重连 / 刷新归位）。 */
export function aiChatRunStatePath(runId: AiChatId): string {
  return `${AiApiPath.Chat}/runs/${encodeURIComponent(String(runId))}`;
}
