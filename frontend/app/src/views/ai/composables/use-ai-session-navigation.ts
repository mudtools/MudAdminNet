import type { AiSessionSummaryItem } from '@mud/contracts/ai';
import type { useAiSessions } from '@mud/core/ai';

import type { Ref } from 'vue';

import type { AiChatRuntime } from './use-ai-runtime';

import { computed, ref } from 'vue';

import { Dialog, showToast } from '@/adapters/mobile-ui';
import { $t as t } from '@/locales';
import { errorMessage } from '@/utils/errors';
import { selectVisibleSessions } from '@mud/core/ai';

import { ensureOnline } from './ensure-online';

/** 消息区句柄：滚动能力由消息区组件自身持有 */
export interface AiMessageAreaHandle {
  isNearBottom(): boolean;
  scrollToBottom(force?: boolean): Promise<void>;
}

export interface AiSessionNavigationDeps {
  messageAreaRef: Ref<AiMessageAreaHandle | undefined>;
  network: { online: boolean };
}

/**
 * AI 对话的会话与知识库范围导航：作用域、历史列表、切换/删除/新建。
 *
 * 打开会话用请求序号丢弃过期响应；历史抽屉开关是这里的唯一状态源。
 */
export function useAiSessionNavigation(
  chat: AiChatRuntime,
  sessions: ReturnType<typeof useAiSessions>,
  route: { query: Record<string, unknown> },
  deps: AiSessionNavigationDeps,
) {
  /** 历史会话打开序号：快速连点时只认最后一次，避免旧响应覆盖新会话 */
  let sessionLoadSeq = 0;

  /**
   * OA-09「就本库提问」：知识库页带 `knowledgeId`/`knowledgeName` 跳进来。
   * 作用域以 `chat.knowledgeBaseId` 为准，库名只用于标题与欢迎语（刷新后拿不到时降级为通用文案）。
   */
  const knowledgeScopeName = ref('');
  const inKnowledgeScope = computed(() => chat.knowledgeBaseId.value !== null);
  const knowledgeScopeTitle = computed(() =>
    knowledgeScopeName.value
      ? t('pages.app.ai.navigation.knowledgeTitle', {
          name: knowledgeScopeName.value,
        })
      : t('pages.app.ai.navigation.knowledgeQaTitle'),
  );

  const historyOpen = ref(false);

  /** 历史会话按当前作用域过滤（知识库作用域只看本库；普通对话看全部） */
  const currentScope = computed(() =>
    chat.knowledgeBaseId.value
      ? { id: chat.knowledgeBaseId.value, kind: 'knowledge' }
      : null,
  );
  const sessionList = sessions.sessions;
  const visibleSessions = computed(() =>
    selectVisibleSessions(sessionList.value, currentScope.value),
  );
  const historyEmptyDescription = computed(() =>
    sessionList.value.length > 0
      ? t('pages.app.ai.navigation.emptyScoped')
      : t('pages.app.ai.navigation.emptyDefault'),
  );

  function invalidateSessionLoad() {
    sessionLoadSeq += 1;
  }

  /**
   * 从知识库页「就本库提问」进入时切到库作用域。
   * 已在同库时直接继续当前会话；已有对话内容时先确认再开新会话
   * （`switchScope` 只丢本地上下文，服务端历史仍可在侧栏回看）。
   */
  async function applyKnowledgeScope() {
    const knowledgeId = String(route.query.knowledgeId ?? '');
    if (!knowledgeId) {
      return;
    }
    knowledgeScopeName.value = String(route.query.knowledgeName ?? '');
    if (String(chat.knowledgeBaseId.value ?? '') === knowledgeId) {
      return;
    }
    if (chat.messages.value.length > 0) {
      try {
        await Dialog.confirm({
          message: t('pages.app.ai.navigation.askLibraryConfirm'),
          title: t('pages.app.ai.navigation.askLibraryTitle'),
        });
      } catch {
        // 用户取消：留在原对话
        return;
      }
    }
    chat.switchScope(knowledgeId);
    await deps.messageAreaRef.value?.scrollToBottom(true);
  }

  function newSession() {
    historyOpen.value = false;
    sessionLoadSeq += 1;
    // 只丢弃当前会话引用，保留服务端历史（删除会话走历史列表里的删除入口）
    chat.newSession();
  }

  async function openHistory() {
    historyOpen.value = true;
    if (deps.network.online) {
      await sessions.refresh();
    }
  }

  async function selectSession(
    sessionItem: AiSessionSummaryItem,
  ): Promise<boolean> {
    if (chat.streaming.value) {
      showToast(t('pages.app.ai.navigation.stopGeneratingFirst'));
      return false;
    }
    if (!ensureOnline(deps.network)) {
      return false;
    }
    const seq = ++sessionLoadSeq;
    try {
      const bubbles = await sessions.loadTurns(sessionItem.sessionId);
      if (seq !== sessionLoadSeq) {
        return false;
      }
      chat.openSession(
        sessionItem.sessionId,
        sessionItem.modelKey,
        bubbles,
        sessionItem.agentId,
        sessionItem.scopeKind,
        sessionItem.scopeId,
      );
      historyOpen.value = false;
      void chat.loadContextUsage();
      return true;
    } catch (caught) {
      if (seq !== sessionLoadSeq) {
        return false;
      }
      showToast({
        message: errorMessage(caught, deps.network.online),
        type: 'fail',
      });
      return false;
    }
  }

  async function removeSession(
    sessionItem: AiSessionSummaryItem,
  ): Promise<boolean> {
    if (!ensureOnline(deps.network)) {
      return false;
    }
    // 当前会话正在生成时禁止删除：服务端删除后本轮落库会与唯一索引冲突
    // （与 PC 端口径一致；非当前会话不受影响，流式中仍可删除）
    if (
      chat.streaming.value &&
      chat.sessionId.value === sessionItem.sessionId
    ) {
      showToast(t('pages.app.ai.navigation.deleteStreamingBlocked'));
      return false;
    }
    try {
      await Dialog.confirm({
        message: t('pages.app.ai.navigation.deleteConfirm', {
          title: sessionItem.title || t('pages.app.ai.history.newSessionTitle'),
        }),
        title: t('pages.app.ai.navigation.deleteTitle'),
      });
    } catch {
      // 用户取消
      return false;
    }
    const removed = await sessions.remove(sessionItem.sessionId);
    if (!removed) {
      showToast(
        sessions.error.value || t('pages.app.ai.navigation.deleteFailed'),
      );
      return false;
    }
    return true;
  }

  /** 打开历史会离开当前对话（本地消息整体替换），已有内容时二次确认避免误点 */
  async function confirmSelectSession(
    sessionItem: AiSessionSummaryItem,
  ): Promise<boolean> {
    if (
      chat.messages.value.length > 0 &&
      chat.sessionId.value !== sessionItem.sessionId
    ) {
      try {
        await Dialog.confirm({
          message: t('pages.app.ai.navigation.switchSessionConfirm'),
          title: t('pages.app.ai.navigation.switchSessionTitle'),
        });
      } catch {
        // 用户取消
        return false;
      }
    }
    return await selectSession(sessionItem);
  }

  /** 历史会话的作用域标签：普通对话不展示 */
  function sessionScopeLabel(sessionItem: AiSessionSummaryItem) {
    if (sessionItem.scopeKind === 'knowledge') {
      return t('pages.app.ai.navigation.scopeKnowledge');
    }
    if (
      sessionItem.agentId !== null &&
      sessionItem.agentId !== undefined &&
      String(sessionItem.agentId) !== ''
    ) {
      return t('pages.app.ai.navigation.scopeAgent');
    }
    return '';
  }

  return {
    knowledgeScopeName,
    knowledgeScopeTitle,
    inKnowledgeScope,
    historyOpen,
    currentScope,
    visibleSessions,
    historyEmptyDescription,
    applyKnowledgeScope,
    invalidateSessionLoad,
    newSession,
    openHistory,
    selectSession,
    confirmSelectSession,
    removeSession,
    sessionScopeLabel,
  };
}
