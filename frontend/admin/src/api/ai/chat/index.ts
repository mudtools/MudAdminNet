import type { PageResult } from '@/api/common';

import type {
  AiRuntimeInfo,
  AiSessionSummaryItem,
  AiSessionTurnsResult,
} from './model';

import { alovaInstance } from '@/utils/http';

enum Api {
  config = '/ai/config',
  consent = '/ai/consent',
  preference = '/ai/preference',
  session = '/ai/session',
}

/**
 * AI 运行时信息（是否启用、模型、上下文活跃窗口、工具列表）
 */
export function getAiConfig() {
  return alovaInstance.get<AiRuntimeInfo>(Api.config);
}

/**
 * 保存当前用户的默认模型（下次进入对话页自动选中；空值 = 恢复跟随系统默认）
 */
export function saveAiPreference(modelKey?: null | string) {
  return alovaInstance.post<void>(Api.preference, { modelKey });
}

/**
 * 确认"上传内容将发送给第三方模型"（POST /ai/consent；幂等）
 */
export function grantAiConsent() {
  return alovaInstance.post<void>(Api.consent);
}

/**
 * 撤回附件使用同意（DELETE /ai/consent；撤回后再次发送附件需重新确认）
 */
export function revokeAiConsent() {
  return alovaInstance.delete<void>(Api.consent);
}

/**
 * 会话列表（GET /ai/session/list；按最后消息时间倒序分页，不含消息正文）
 */
export function listAiSessions(pageNum = 1, pageSize = 20) {
  return alovaInstance.get<PageResult<AiSessionSummaryItem>>(
    `${Api.session}/list`,
    { params: { pageNum, pageSize } },
  );
}

/**
 * 会话轮次（GET /ai/session/{id}/turns；beforeSeq 向上翻页，默认取最近 limit 条）
 */
export function getAiSessionTurns(
  sessionId: string,
  beforeSeq?: null | number,
  limit = 20,
) {
  return alovaInstance.get<AiSessionTurnsResult>(
    `${Api.session}/${encodeURIComponent(sessionId)}/turns`,
    { params: { beforeSeq, limit } },
  );
}

/**
 * 回滚会话最后一轮（POST /ai/session/{id}/rollback；供"重新生成/编辑重发"使用）
 */
export function rollbackAiSessionTurn(sessionId: string) {
  return alovaInstance.post<boolean>(
    `${Api.session}/${encodeURIComponent(sessionId)}/rollback`,
  );
}

/**
 * 删除会话（逻辑删会话 + 物理删轮次）
 */
export function deleteAiSession(sessionId: string) {
  return alovaInstance.delete<boolean>(
    `${Api.session}/${encodeURIComponent(sessionId)}`,
  );
}
