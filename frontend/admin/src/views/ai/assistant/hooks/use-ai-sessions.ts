import type { AiSessionSummaryItem } from '@/api/ai/chat/model';

import type { AiChatBubble } from './use-ai-chat';

import { computed, ref } from 'vue';

import {
  deleteAiSession,
  getAiSessionTurns,
  listAiSessions,
} from '@/api/ai/chat';

import { dedupeAiChatCitations } from '../model/chat-citation';

/** 与后端分页上限一致（AiChatSessionStore.MaxPageSize） */
const PAGE_SIZE = 20;
/** 打开历史会话时单次加载的轮次上限（服务端按 limit 截断并回报 hasMore） */
const TURNS_PAGE_SIZE = 40;

/**
 * 会话列表组合式函数（M2）：
 * - 列表分页（按最后消息时间倒序），翻页按 sessionId 去重，避免新会话插入导致重复；
 * - 打开会话时按服务端轮次重建气泡（服务端是历史唯一真相）；
 * - 删除同时清理列表与本地选中态。
 */
export function useAiSessions() {
  const sessions = ref<AiSessionSummaryItem[]>([]);
  const total = ref(0);
  const loading = ref(false);
  const error = ref('');
  const pageNum = ref(1);

  const hasMore = computed(() => sessions.value.length < total.value);

  async function refresh() {
    loading.value = true;
    error.value = '';
    try {
      const result = await listAiSessions(1, PAGE_SIZE);
      sessions.value = result.rows;
      total.value = result.total;
      pageNum.value = 1;
    } catch (caught) {
      error.value =
        caught instanceof Error ? caught.message : '会话列表加载失败';
    } finally {
      loading.value = false;
    }
  }

  async function loadMore() {
    if (loading.value || !hasMore.value) {
      return;
    }
    loading.value = true;
    try {
      const next = pageNum.value + 1;
      const result = await listAiSessions(next, PAGE_SIZE);
      const seen = new Set(sessions.value.map((item) => item.sessionId));
      sessions.value = [
        ...sessions.value,
        ...result.rows.filter((item) => !seen.has(item.sessionId)),
      ];
      total.value = result.total;
      pageNum.value = next;
    } catch (caught) {
      error.value =
        caught instanceof Error ? caught.message : '会话列表加载失败';
    } finally {
      loading.value = false;
    }
  }

  /** 删除会话；返回是否删除成功（失败时不改本地列表，由调用方提示） */
  async function remove(sessionId: string) {
    try {
      await deleteAiSession(sessionId);
    } catch (caught) {
      error.value = caught instanceof Error ? caught.message : '删除会话失败';
      return false;
    }
    sessions.value = sessions.value.filter(
      (item) => item.sessionId !== sessionId,
    );
    total.value = Math.max(0, total.value - 1);
    return true;
  }

  /** 读取会话轮次并映射为页面气泡（附随元数据原样回显） */
  async function loadTurns(sessionId: string): Promise<AiChatBubble[]> {
    const result = await getAiSessionTurns(sessionId, null, TURNS_PAGE_SIZE);
    return result.turns.map((turn) => {
      const citations = dedupeAiChatCitations(turn.citations);
      return {
        id: `history-${turn.seq}`,
        role: turn.role,
        content: turn.content,
        ...(turn.attachments?.length ? { attachments: turn.attachments } : {}),
        ...(citations.length > 0 ? { citations } : {}),
      };
    });
  }

  return {
    sessions,
    total,
    loading,
    error,
    hasMore,
    refresh,
    loadMore,
    remove,
    loadTurns,
  };
}
