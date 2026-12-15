import type { AiChatId } from '@mud/contracts/ai';

/**
 * 最近活跃会话的本地定位快照：只存会话定位与绑定元数据，
 * 消息正文仍以服务端会话库为唯一真相（进入页面后按 sessionId 拉取轮次重建）。
 * 离开页面再回来（页面组件被卸载后重新挂载）时据此自动恢复上次对话。
 */
export interface AiActiveSessionSnapshot {
  agentId: AiChatId | null;
  modelKey: string;
  savedAt: number;
  scopeId?: AiChatId | null;
  scopeKind?: null | string;
  sessionId: string;
}

type StorageLike = Pick<Storage, 'getItem' | 'removeItem' | 'setItem'>;

const ACTIVE_SESSION_KEY = 'mud:ai:active-session';

function defaultStorage(): null | StorageLike {
  try {
    return globalThis.localStorage ?? null;
  } catch {
    return null;
  }
}

function parseSnapshot(raw: null | string): AiActiveSessionSnapshot | null {
  if (!raw) {
    return null;
  }
  try {
    const value: unknown = JSON.parse(raw);
    if (!value || typeof value !== 'object') {
      return null;
    }
    const record = value as Record<string, unknown>;
    const sessionId =
      typeof record.sessionId === 'string' ? record.sessionId.trim() : '';
    if (!sessionId) {
      return null;
    }
    const agentId =
      typeof record.agentId === 'string' || typeof record.agentId === 'number'
        ? record.agentId
        : null;
    const scopeId =
      typeof record.scopeId === 'string' || typeof record.scopeId === 'number'
        ? record.scopeId
        : null;
    return {
      agentId,
      modelKey: typeof record.modelKey === 'string' ? record.modelKey : '',
      savedAt:
        typeof record.savedAt === 'number' && Number.isFinite(record.savedAt)
          ? record.savedAt
          : 0,
      scopeId,
      scopeKind: typeof record.scopeKind === 'string' ? record.scopeKind : null,
      sessionId,
    };
  } catch {
    return null;
  }
}

export function readActiveAiSession(
  storage: null | StorageLike = defaultStorage(),
): AiActiveSessionSnapshot | null {
  if (!storage) {
    return null;
  }
  try {
    return parseSnapshot(storage.getItem(ACTIVE_SESSION_KEY));
  } catch {
    return null;
  }
}

export function writeActiveAiSession(
  snapshot: AiActiveSessionSnapshot,
  storage: null | StorageLike = defaultStorage(),
): void {
  if (!storage) {
    return;
  }
  try {
    storage.setItem(ACTIVE_SESSION_KEY, JSON.stringify(snapshot));
  } catch {
    // 隐私模式禁用存储时忽略：仅失去自动恢复能力，不阻断对话
  }
}

export function clearActiveAiSession(
  storage: null | StorageLike = defaultStorage(),
): void {
  if (!storage) {
    return;
  }
  try {
    storage.removeItem(ACTIVE_SESSION_KEY);
  } catch {
    // 同写入：存储不可用时静默忽略
  }
}
