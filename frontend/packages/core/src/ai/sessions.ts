import type {
  AiChatCompactionItem,
  AiSessionSummaryItem,
} from '@mud/contracts/ai';

import type { AiChatBubble } from './chat.js';
import type { AiApi } from './client.js';

import { computed, ref } from 'vue';

import { dedupeAiChatCitations } from './chat-citation.js';

/** 与后端分页上限一致（AiChatSessionStore.MaxPageSize） */
const PAGE_SIZE = 20;
/** 打开历史会话时单次加载的轮次上限（服务端按 limit 截断并回报 hasMore） */
const TURNS_PAGE_SIZE = 40;

/**
 * 会话列表组合式函数：
 * - 列表分页（按最后消息时间倒序），翻页按 sessionId 去重，避免新会话插入导致重复；
 * - 打开会话时按服务端轮次重建气泡（服务端是历史唯一真相）；
 * - 删除同时清理列表与本地选中态。
 */
export function useAiSessions(api: AiApi) {
  const sessions = ref<AiSessionSummaryItem[]>([]);
  const total = ref(0);
  const loading = ref(false);
  const error = ref('');
  const pageNum = ref(1);
  /** 列表请求序号：只接受最新一次 refresh/loadMore 的结果，避免乱序覆盖 */
  let listRequestSeq = 0;
  /** 压缩记录请求序号：切换会话或清理后旧响应不得写回 */
  let compactionsRequestSeq = 0;

  const hasMore = computed(() => sessions.value.length < total.value);

  async function refresh() {
    const seq = ++listRequestSeq;
    loading.value = true;
    error.value = '';
    try {
      const result = await api.listSessions(1, PAGE_SIZE);
      if (seq !== listRequestSeq) {
        return;
      }
      sessions.value = result.rows;
      total.value = result.total;
      pageNum.value = 1;
    } catch (caught) {
      if (seq !== listRequestSeq) {
        return;
      }
      error.value =
        caught instanceof Error ? caught.message : '会话列表加载失败';
    } finally {
      if (seq === listRequestSeq) {
        loading.value = false;
      }
    }
  }

  async function loadMore() {
    if (loading.value || !hasMore.value) {
      return;
    }
    const seq = ++listRequestSeq;
    loading.value = true;
    try {
      const next = pageNum.value + 1;
      const result = await api.listSessions(next, PAGE_SIZE);
      if (seq !== listRequestSeq) {
        return;
      }
      const seen = new Set(sessions.value.map((item) => item.sessionId));
      sessions.value = [
        ...sessions.value,
        ...result.rows.filter((item) => !seen.has(item.sessionId)),
      ];
      total.value = result.total;
      pageNum.value = next;
    } catch (caught) {
      if (seq !== listRequestSeq) {
        return;
      }
      error.value =
        caught instanceof Error ? caught.message : '会话列表加载失败';
    } finally {
      if (seq === listRequestSeq) {
        loading.value = false;
      }
    }
  }

  /** 删除会话；返回是否删除成功（失败时不改本地列表，由调用方提示） */
  async function remove(sessionId: string) {
    try {
      await api.deleteSession(sessionId);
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

  /**
   * 读取会话轮次并映射为页面气泡（附随元数据原样回显）。
   * 轮次携带 seq，供压缩记录按「第 N 轮之前」插入时间线。
   */
  async function loadTurns(sessionId: string): Promise<AiChatBubble[]> {
    const result = await api.sessionTurns(sessionId, null, TURNS_PAGE_SIZE);
    return result.turns.map((turn) => {
      const citations = dedupeAiChatCitations(turn.citations);
      // Token/耗时/反馈仅助手行有意义；缺失按缺失态处理（不落 0 字段）
      const isAssistant = turn.role === 'assistant';
      return {
        id: `history-${turn.seq}`,
        role: turn.role,
        content: turn.content,
        seq: turn.seq,
        ...(turn.attachments?.length ? { attachments: turn.attachments } : {}),
        ...(citations.length > 0 ? { citations } : {}),
        // 已落库的思考内容按实时流气泡同口径回放，重新打开历史会话不丢推理
        ...(turn.reasoningContent ? { reasoning: turn.reasoningContent } : {}),
        ...(isAssistant && turn.modelKey ? { modelKey: turn.modelKey } : {}),
        ...(isAssistant && turn.degradedFrom
          ? { degradedFrom: turn.degradedFrom }
          : {}),
        ...(isAssistant &&
        typeof turn.inputTokens === 'number' &&
        turn.inputTokens > 0
          ? { inputTokens: turn.inputTokens }
          : {}),
        ...(isAssistant &&
        typeof turn.outputTokens === 'number' &&
        turn.outputTokens > 0
          ? { outputTokens: turn.outputTokens }
          : {}),
        ...(isAssistant &&
        typeof turn.durationMs === 'number' &&
        turn.durationMs > 0
          ? { durationMs: turn.durationMs }
          : {}),
        // 历史完成时间用轮次创建时间兜底（服务端成功轮次的真实完成时间即落库时刻）
        ...(isAssistant ? { completedAt: turn.createTime } : {}),
        ...(isAssistant && turn.feedback ? { feedback: turn.feedback } : {}),
      };
    });
  }

  /** 压缩记录（新的在前）；失败不阻断会话打开，仅无时间线提示 */
  const compactions = ref<AiChatCompactionItem[]>([]);

  async function loadCompactions(sessionId: string) {
    const seq = ++compactionsRequestSeq;
    try {
      const result = await api.compactions(sessionId);
      if (seq === compactionsRequestSeq) {
        compactions.value = result;
      }
    } catch {
      if (seq === compactionsRequestSeq) {
        compactions.value = [];
      }
    }
  }

  function clearCompactions() {
    compactionsRequestSeq += 1;
    compactions.value = [];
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
    compactions,
    loadCompactions,
    clearCompactions,
  };
}
