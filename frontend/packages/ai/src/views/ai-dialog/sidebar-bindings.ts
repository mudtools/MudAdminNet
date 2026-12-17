import type { AiSessionSummaryItem } from '@mud/contracts/ai';

import type { ComputedRef } from 'vue';

import type { AiDialogChat } from './composable-types';
import type { useAiDialogSessions } from './composables/use-ai-dialog-sessions';

import { computed } from 'vue';

/** 会话组合式函数的返回命名空间（只取侧栏绑定用到的部分） */
type SessionNavigation = ReturnType<typeof useAiDialogSessions>;

/** 侧栏 / 抽屉共用的 SessionSidebar 绑定（props + onXxx 事件，供 v-bind 透传） */
export interface SessionSidebarBindings {
  activeSessionId: string;
  error: string;
  hasMore: boolean;
  loading: boolean;
  onLoadMore: () => void;
  onNew: () => void;
  onRemove: (sessionId: string) => void;
  onRetry: () => void;
  onSelect: (session: AiSessionSummaryItem) => void;
  sessions: AiSessionSummaryItem[];
  streaming: boolean;
}

/**
 * 历史侧栏与窄屏抽屉渲染同一个 SessionSidebar，绑定只构造一次。
 * 输入会话组合式函数的返回命名空间与聊天状态机，避免模板重复罗列同样的 props/事件。
 */
export function createSessionSidebarBindings(
  chat: Pick<AiDialogChat, 'sessionId' | 'streaming'>,
  sessions: Pick<
    SessionNavigation,
    | 'handleNewSession'
    | 'handleRemoveSession'
    | 'handleSelectSession'
    | 'loadMoreSessions'
    | 'refreshSessions'
    | 'sessionsError'
    | 'sessionsHasMore'
    | 'sessionsLoading'
    | 'visibleSessions'
  >,
): ComputedRef<SessionSidebarBindings> {
  return computed(() => ({
    activeSessionId: chat.sessionId.value,
    error: sessions.sessionsError.value,
    hasMore: sessions.sessionsHasMore.value,
    loading: sessions.sessionsLoading.value,
    onLoadMore: sessions.loadMoreSessions,
    onNew: sessions.handleNewSession,
    onRemove: sessions.handleRemoveSession,
    onRetry: sessions.refreshSessions,
    onSelect: sessions.handleSelectSession,
    sessions: sessions.visibleSessions.value,
    streaming: chat.streaming.value,
  }));
}
