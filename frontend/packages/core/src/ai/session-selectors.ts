import type { AiChatId, AiSessionSummaryItem } from '@mud/contracts/ai';

/**
 * 历史会话可见性过滤条件。
 * - `kind=knowledge`：库内问答作用域，按知识库 ID 过滤；
 * - `kind=agent`：智能体作用域，按智能体 ID 过滤；
 * - 未提供 `id` 时视为普通对话，返回全部会话。
 */
export interface AiSessionScope {
  kind?: null | string;
  id?: AiChatId | null;
}

/**
 * 过滤当前作用域可见的历史会话（PC / APP 共用）。
 *
 * 作用域隔离的意义：在锁定知识库的面板里不能点开另一作用域的会话，
 * 否则会把不相关上下文带进当前问答。
 */
export function selectVisibleSessions(
  sessions: AiSessionSummaryItem[],
  scope?: AiSessionScope | null,
): AiSessionSummaryItem[] {
  const scopeId = scope?.id;
  if (
    !scope ||
    scopeId === null ||
    scopeId === undefined ||
    String(scopeId) === ''
  ) {
    return sessions;
  }
  if (scope.kind === 'agent') {
    return sessions.filter(
      (item) =>
        item.scopeKind !== 'knowledge' &&
        String(item.agentId ?? '') === String(scopeId),
    );
  }
  return sessions.filter(
    (item) =>
      item.scopeKind === 'knowledge' &&
      String(item.scopeId ?? '') === String(scopeId),
  );
}
