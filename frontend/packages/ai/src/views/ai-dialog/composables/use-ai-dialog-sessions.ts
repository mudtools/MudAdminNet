import type { ID } from '@mud/contracts';
import type { AiSessionSummaryItem } from '@mud/contracts/ai';
import type { AiActiveSessionSnapshot } from '@mud/core/ai';

import type {
  AiDialogChat,
  AiDialogMessageList,
  AiDialogSessions,
} from '../composable-types';
import type { AiDialogProps } from '../dialog-props';

import {
  computed,
  getCurrentScope,
  nextTick,
  onScopeDispose,
  ref,
  watch,
} from 'vue';

import {
  clearActiveAiSession,
  selectVisibleSessions,
  writeActiveAiSession,
} from '@mud/core/ai';
import { message } from 'antdv-next';

import { useIsScoped, usePersistActiveSession } from '../scope';

/** 离开页面时中止在途流后服务端落库可能晚于下次进入：刚保存的快照空轮次时短暂重试一次 */
const RESTORE_RETRY_DELAY_MS = 400;
const RESTORE_RETRY_WINDOW_MS = 15_000;

/**
 * 会话组合式函数：活动会话本地持久化与恢复重试、作用域过滤、选择/删除/新建、历史抽屉。
 * 输入聊天状态机与会话列表状态，输出壳模板所需的状态与动作。
 */
export function useAiDialogSessions(
  chat: AiDialogChat,
  sessions: AiDialogSessions,
  props: AiDialogProps,
  options: {
    messageListRef: { value: AiDialogMessageList | undefined };
    picking: { value: boolean };
    /** 卡片墙选中后把开场问题直接发出（由 attachments 提供） */
    quickSend?: (text: string) => Promise<void>;
  },
) {
  /** 历史会话打开序号：快速连点时只认最后一次，避免旧响应覆盖新会话 */
  let sessionLoadSeq = 0;

  const historyOpen = ref(false);
  const isScoped = useIsScoped(props);
  const persistActiveSession = usePersistActiveSession(props, isScoped);

  /** 恢复重试定时器：卸载或作废弃置时清理，避免悬挂回调 */
  let retryTimer: null | ReturnType<typeof setTimeout> = null;

  function clearRetryTimer() {
    if (retryTimer !== null) {
      clearTimeout(retryTimer);
      retryTimer = null;
    }
  }

  if (getCurrentScope()) {
    onScopeDispose(clearRetryTimer);
  }

  /** 切换会话/新会话/切换智能体时作废在途的历史加载 */
  function invalidateSessionLoad() {
    sessionLoadSeq += 1;
    clearRetryTimer();
    sessions.clearCompactions();
  }

  /** 侧栏只展示当前作用域的历史，避免在锁定面板里点开另一作用域的会话 */
  const visibleSessions = computed(() =>
    selectVisibleSessions(
      sessions.sessions.value,
      isScoped.value ? { id: props.knowledgeBaseId, kind: 'knowledge' } : null,
    ),
  );

  watch(
    () => props.knowledgeBaseId,
    (value) => chat.switchScope(value ?? null),
    { immediate: true },
  );

  /**
   * 草稿版本变化 = 换了一份配置：清空本地消息与会话引用重新开聊。
   * sessionId 每轮由预览端点重建，旧的本地引用不能留给下一版。
   */
  watch(
    () => props.previewAgentVersionId,
    () => {
      chat.newSession();
    },
  );

  /**
   * 一轮生成结束后刷新压缩记录：服务端可能在本轮触发被动压缩，
   * 时间线需及时出现「第 N 轮前已压缩为摘要」条目。
   */
  watch(chat.streaming, (value) => {
    if (!value && chat.sessionId.value) {
      void sessions.loadCompactions(chat.sessionId.value);
    }
  });

  /**
   * 会话定位随当前会话绑定元数据一起落本地：
   * 管理端菜单默认不缓存组件，切页会卸载本组件，回来后靠这份定位从服务端轮次恢复对话。
   */
  watch(
    [chat.sessionId, chat.modelKey, chat.agentId, chat.knowledgeBaseId],
    ([id, model, agent, knowledgeBase], previous) => {
      if (!persistActiveSession.value) {
        return;
      }
      if (!id) {
        // 仅在从有会话切到无会话（新会话/清空/删除/换模型）时清理；
        // 首屏空会话期间初始化智能体与模型不得清掉待恢复的本地定位
        if (previous?.[0]) {
          clearActiveAiSession();
        }
        return;
      }
      const scoped =
        knowledgeBase !== null &&
        knowledgeBase !== undefined &&
        String(knowledgeBase) !== '';
      writeActiveAiSession({
        agentId: agent,
        modelKey: model,
        savedAt: Date.now(),
        scopeId: scoped ? knowledgeBase : null,
        scopeKind: scoped ? 'knowledge' : 'agent',
        sessionId: id,
      });
    },
  );

  /** 侧栏不展示时不刷新列表（库内问答面板无侧栏，避免每条消息多一次列表请求） */
  function refreshSessionsIfVisible() {
    if (props.showSessionSidebar) {
      void sessions.refresh();
    }
  }

  /** 窄屏打开历史抽屉时顺带刷新一次，避免看到过期列表 */
  function openHistoryDrawer() {
    historyOpen.value = true;
    refreshSessionsIfVisible();
  }

  function wait(ms: number) {
    return new Promise<void>((resolve) => {
      retryTimer = setTimeout(() => {
        retryTimer = null;
        resolve();
      }, ms);
    });
  }

  /** 按本地定位从服务端轮次恢复上次对话；恢复失败不抢占首屏 */
  async function restoreActiveSession(
    candidate: AiActiveSessionSnapshot | null,
  ): Promise<boolean> {
    if (!candidate) {
      return false;
    }
    const seq = ++sessionLoadSeq;
    try {
      let bubbles = await sessions.loadTurns(candidate.sessionId);
      if (seq !== sessionLoadSeq) {
        return false;
      }
      if (
        bubbles.length === 0 &&
        Date.now() - candidate.savedAt < RESTORE_RETRY_WINDOW_MS
      ) {
        await wait(RESTORE_RETRY_DELAY_MS);
        if (seq !== sessionLoadSeq) {
          return false;
        }
        bubbles = await sessions.loadTurns(candidate.sessionId);
      }
      if (bubbles.length === 0) {
        // 会话已删除或当时零产出未落库：清掉失效定位
        clearActiveAiSession();
        return false;
      }
      const summary = sessions.sessions.value.find(
        (item) => item.sessionId === candidate.sessionId,
      );
      if (summary) {
        chat.openSession(
          summary.sessionId,
          summary.modelKey,
          bubbles,
          summary.agentId,
          summary.scopeKind,
          summary.scopeId,
        );
      } else {
        chat.openSession(
          candidate.sessionId,
          candidate.modelKey,
          bubbles,
          candidate.agentId,
          candidate.scopeKind,
          candidate.scopeId,
        );
      }
      historyOpen.value = false;
      options.picking.value = false;
      await nextTick();
      await options.messageListRef.value?.scrollToBottom();
      void chat.loadContextUsage();
      void sessions.loadCompactions(candidate.sessionId);
      return true;
    } catch {
      // 网络暂不可用等错误：保留定位，本次按普通首屏展示，避免恢复失败弹错误横幅
      return false;
    }
  }

  /** 打开历史会话：按服务端轮次重建消息，并沿用会话绑定的模型 */
  async function handleSelectSession(session: AiSessionSummaryItem) {
    if (chat.streaming.value) {
      message.warning('生成中，请先停止当前回答再切换会话');
      return;
    }
    if (session.sessionId === chat.sessionId.value) {
      return;
    }
    const seq = ++sessionLoadSeq;
    try {
      const bubbles = await sessions.loadTurns(session.sessionId);
      if (seq !== sessionLoadSeq) {
        return;
      }
      chat.openSession(
        session.sessionId,
        session.modelKey,
        bubbles,
        session.agentId,
        session.scopeKind,
        session.scopeId,
      );
      // 从窄屏抽屉或卡片墙进入会话：收起抽屉，回到对话视图
      historyOpen.value = false;
      options.picking.value = false;
      await options.messageListRef.value?.scrollToBottom();
      void chat.loadContextUsage();
      void sessions.loadCompactions(session.sessionId);
    } catch (caught) {
      if (seq !== sessionLoadSeq) {
        return;
      }
      chat.error.value =
        caught instanceof Error ? caught.message : '历史会话加载失败';
    }
  }

  /** 删除会话；若删的是当前会话，本地上下文一并丢弃 */
  async function handleRemoveSession(targetSessionId: string) {
    // 当前会话正在生成时禁止删除：服务端删除后本轮落库会与唯一索引冲突
    if (chat.streaming.value && chat.sessionId.value === targetSessionId) {
      message.warning('生成中，暂不能删除当前会话');
      return;
    }
    invalidateSessionLoad();
    const removed = await sessions.remove(targetSessionId);
    if (!removed) {
      return;
    }
    if (chat.sessionId.value === targetSessionId) {
      // 先清空本地 sessionId，再走统一清理（避免 clear() 重复删除刚删掉的会话）
      chat.sessionId.value = '';
      await chat.clear();
    }
  }

  /** 新会话：只丢弃当前会话引用，不删除服务端历史（删除走「清空对话」并需确认） */
  async function handleNewSession() {
    invalidateSessionLoad();
    options.picking.value = false;
    historyOpen.value = false;
    chat.newSession();
    if (props.showSessionSidebar) {
      await sessions.refresh();
    }
  }

  /** 首屏卡片选中：切到该智能体，并把卡片上的开场问题直接发出去 */
  async function handleAgentPicked(payload: {
    agentId: ID;
    question?: null | string;
  }) {
    options.picking.value = false;
    invalidateSessionLoad();
    await chat.switchAgent(payload.agentId);
    if (payload.question?.trim() && options.quickSend) {
      await options.quickSend(payload.question);
    }
  }

  return {
    compactions: sessions.compactions,
    historyOpen,
    invalidateSessionLoad,
    isScoped,
    loadMoreSessions: sessions.loadMore,
    openHistoryDrawer,
    persistActiveSession,
    refreshSessions: sessions.refresh,
    refreshSessionsIfVisible,
    restoreActiveSession,
    sessionsError: sessions.error,
    sessionsHasMore: sessions.hasMore,
    sessionsLoading: sessions.loading,
    handleAgentPicked,
    handleNewSession,
    handleRemoveSession,
    handleSelectSession,
    visibleSessions,
  };
}
