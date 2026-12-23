import type {
  AiChatCitation,
  SetAiTurnFeedbackRequest,
} from '@mud/contracts/ai';

import type { Ref } from 'vue';

import type { AiChatBubble } from './chat.js';
import type { AiApi } from './client.js';

import { ref } from 'vue';

import { isAiFeedbackReasonCode } from '@mud/contracts/ai';

import { aiChatCitationKey } from './chat-citation.js';

/* ==================== 纯函数：元信息格式化与引用文本 ==================== */

/** Token 计数的展示口径：undefined / null / 0 一律视为缺失（返回「—」），绝不显示假 0。 */
export function formatTokenCount(value?: null | number): string {
  return typeof value === 'number' && Number.isFinite(value) && value > 0
    ? value.toLocaleString('zh-CN')
    : '—';
}

export interface AiTokenSummary {
  /** 输入 Token 展示文案（缺失为「—」） */
  input: string;
  /** 输出 Token 展示文案（缺失为「—」） */
  output: string;
  /** 总 Token 展示文案（任一缺失即为「—」，不把缺失当 0 相加） */
  total: string;
  /** 是否至少有一项可用（供整行/整块显隐） */
  available: boolean;
}

/**
 * Token 汇总（输入/输出/总量）。
 * 上游未返回（undefined/null/0）走缺失态「—」；只有两项都可用时才给出总量。
 */
export function formatTokenSummary(
  inputTokens?: null | number,
  outputTokens?: null | number,
): AiTokenSummary {
  const input = formatTokenCount(inputTokens);
  const output = formatTokenCount(outputTokens);
  const hasInput = input !== '—';
  const hasOutput = output !== '—';
  return {
    input,
    output,
    total:
      hasInput && hasOutput
        ? formatTokenCount((inputTokens ?? 0) + (outputTokens ?? 0))
        : '—',
    available: hasInput || hasOutput,
  };
}

/** 耗时展示：不足 1s 用 ms，否则换算为 s；缺失/非正数返回「—」。 */
export function formatDuration(ms?: null | number): string {
  if (typeof ms !== 'number' || !Number.isFinite(ms) || ms <= 0) {
    return '—';
  }
  return ms < 1000 ? `${Math.round(ms)} ms` : `${(ms / 1000).toFixed(2)} s`;
}

function pad2(value: number): string {
  return String(value).padStart(2, '0');
}

function isSameDay(a: Date, b: Date): boolean {
  return (
    a.getFullYear() === b.getFullYear() &&
    a.getMonth() === b.getMonth() &&
    a.getDate() === b.getDate()
  );
}

/**
 * 相对时间（PRD-33 FR-5）：
 * 刚刚 / N 分钟前 / N 小时前 / 昨天 HH:mm / MM-DD HH:mm，超过 7 天展示 YYYY-MM-DD HH:mm。
 * 入参支持 ISO 字符串、时间戳或 Date；缺失/非法返回空串（由调用方隐藏该项）。
 */
export function formatRelativeTime(
  time?: Date | null | number | string,
  now: Date = new Date(),
): string {
  if (time === null || time === undefined || time === '') {
    return '';
  }
  const date = time instanceof Date ? time : new Date(time);
  if (Number.isNaN(date.getTime())) {
    return '';
  }

  const diffMs = now.getTime() - date.getTime();
  if (diffMs < 60_000) {
    return '刚刚';
  }
  if (isSameDay(date, now)) {
    const minutes = Math.floor(diffMs / 60_000);
    return minutes < 60
      ? `${minutes} 分钟前`
      : `${Math.floor(minutes / 60)} 小时前`;
  }

  const hm = `${pad2(date.getHours())}:${pad2(date.getMinutes())}`;
  const yesterday = new Date(now);
  yesterday.setDate(now.getDate() - 1);
  if (isSameDay(date, yesterday)) {
    return `昨天 ${hm}`;
  }
  if (diffMs < 7 * 24 * 60 * 60 * 1000) {
    return `${pad2(date.getMonth() + 1)}-${pad2(date.getDate())} ${hm}`;
  }
  return `${date.getFullYear()}-${pad2(date.getMonth() + 1)}-${pad2(date.getDate())} ${hm}`;
}

/** 完整时间（悬浮/详情用）。 */
export function formatFullTime(time?: Date | null | number | string): string {
  if (time === null || time === undefined || time === '') {
    return '';
  }
  const date = time instanceof Date ? time : new Date(time);
  if (Number.isNaN(date.getTime())) {
    return '';
  }
  return `${date.getFullYear()}-${pad2(date.getMonth() + 1)}-${pad2(date.getDate())} ${pad2(date.getHours())}:${pad2(date.getMinutes())}:${pad2(date.getSeconds())}`;
}

/**
 * 引用复制文本（更多菜单「复制引用」）：按正文角标顺序（chunkNo 升序）逐条输出，
 * 格式 `[n] 《文档名》（知识库名）片段 k`；无有效引用返回空串。
 */
export function buildCitationCopyText(
  citations?: AiChatCitation[] | null,
): string {
  const seen = new Set<string>();
  const sorted = [...(citations ?? [])]
    .filter((citation) => {
      const key = aiChatCitationKey(citation);
      if (seen.has(key)) {
        return false;
      }
      seen.add(key);
      return true;
    })
    .sort((a, b) => (a.chunkNo ?? 0) - (b.chunkNo ?? 0));

  return sorted
    .map((citation, index) => {
      const docName =
        citation.fileName || citation.documentCode || '未命名文档';
      const knowledgeName = citation.knowledgeName || '未知知识库';
      const chunk =
        typeof citation.chunkNo === 'number' && citation.chunkNo > 0
          ? `片段 ${citation.chunkNo}`
          : '';
      return `[${index + 1}] 《${docName}》（${knowledgeName}）${chunk}`.trimEnd();
    })
    .join('\n');
}

/* ==================== 反馈状态机（三端共用） ==================== */

/** 归一化提交载荷：good 强制清空原因与备注；bad 的原因码裁剪未知项。 */
export function normalizeFeedbackPayload(
  payload: SetAiTurnFeedbackRequest,
): SetAiTurnFeedbackRequest {
  if (payload.rating === 'good') {
    return { rating: 'good', reasonTags: [], comment: null };
  }
  const tags = (payload.reasonTags ?? [])
    .map((tag) => tag.trim())
    // 只保留稳定码：未知码/空白直接丢弃，绝不原样提交给服务端
    .filter((tag) => tag.length > 0 && isAiFeedbackReasonCode(tag))
    .filter((tag, index, all) => all.indexOf(tag) === index)
    .slice(0, 3);
  const comment = payload.comment?.trim();
  return {
    rating: 'bad',
    reasonTags: tags,
    comment: comment ? comment : null,
  };
}

export interface AiFeedbackDeps {
  api: AiApi;
  sessionId: Ref<string>;
  messages: Ref<AiChatBubble[]>;
}

export interface AiFeedbackNotice {
  /** 提交成功提示（「反馈已提交」/「已取消反馈」），自动消退 */
  text: string;
}

/**
 * 回答反馈组合式函数（PRD-33 FR-3）：
 * - 只对助手消息且带 seq 的气泡生效（流式落库失败时无 seq，天然不可反馈）；
 * - 乐观更新 + 失败回滚 + 请求中防重（同一气泡）；
 * - 以服务端返回校准本地（PUT 返回最新反馈，DELETE 返回 null）。
 */
export function useAiFeedback(deps: AiFeedbackDeps) {
  const { api } = deps;
  /**
   * 正在提交反馈的消息 id 集合：同一气泡防重，不同气泡互不阻塞。
   * （单一 id 会让并发提交互相覆盖，导致先发的请求失去防重保护。）
   */
  const pendingIds = ref<Set<string>>(new Set());
  const error = ref('');
  const notice = ref<AiFeedbackNotice | null>(null);
  let noticeTimer: ReturnType<typeof setTimeout> | undefined;

  function showNotice(text: string) {
    notice.value = { text };
    if (noticeTimer !== undefined) {
      clearTimeout(noticeTimer);
    }
    noticeTimer = setTimeout(() => {
      notice.value = null;
      noticeTimer = undefined;
    }, 1500);
  }

  function targetOf(messageId: string): AiChatBubble | undefined {
    return deps.messages.value.find((item) => item.id === messageId);
  }

  /** 可反馈前提：助手消息且服务端已下发 seq（落库成功）。 */
  function canFeedback(
    message: AiChatBubble | undefined,
  ): message is AiChatBubble & { seq: number } {
    return !!message && message.role === 'assistant' && !!message.seq;
  }

  async function setFeedback(
    messageId: string,
    payload: SetAiTurnFeedbackRequest,
  ): Promise<boolean> {
    const message = targetOf(messageId);
    if (!canFeedback(message) || pendingIds.value.has(messageId)) {
      return false;
    }
    const sessionId = deps.sessionId.value;
    if (!sessionId) {
      return false;
    }
    // canFeedback 已保证 seq 存在（类型谓词收窄为 number）
    const seq = message.seq;

    const normalized = normalizeFeedbackPayload(payload);
    const previous = message.feedback;
    pendingIds.value = new Set(pendingIds.value).add(messageId);
    error.value = '';
    message.feedback = {
      rating: normalized.rating,
      reasonTags: [...(normalized.reasonTags ?? [])],
      comment: normalized.comment ?? null,
      updateTime: new Date().toISOString(),
    };

    try {
      const result = await api.setTurnFeedback(sessionId, seq, normalized);
      message.feedback = result
        ? { ...result, reasonTags: [...result.reasonTags] }
        : null;
      showNotice('反馈已提交');
      return true;
    } catch (caught) {
      // 回滚到操作前状态，允许用户重试
      message.feedback = previous;
      error.value =
        caught instanceof Error ? caught.message : '反馈提交失败，请重试';
      return false;
    } finally {
      const next = new Set(pendingIds.value);
      next.delete(messageId);
      pendingIds.value = next;
    }
  }

  async function clearFeedback(messageId: string): Promise<boolean> {
    const message = targetOf(messageId);
    if (!canFeedback(message) || pendingIds.value.has(messageId)) {
      return false;
    }
    const sessionId = deps.sessionId.value;
    if (!sessionId) {
      return false;
    }
    // canFeedback 已保证 seq 存在（类型谓词收窄为 number）
    const seq = message.seq;

    const previous = message.feedback;
    pendingIds.value = new Set(pendingIds.value).add(messageId);
    error.value = '';
    message.feedback = null;

    try {
      const result = await api.clearTurnFeedback(sessionId, seq);
      message.feedback = result
        ? { ...result, reasonTags: [...result.reasonTags] }
        : null;
      showNotice('已取消反馈');
      return true;
    } catch (caught) {
      message.feedback = previous;
      error.value =
        caught instanceof Error ? caught.message : '反馈提交失败，请重试';
      return false;
    } finally {
      const next = new Set(pendingIds.value);
      next.delete(messageId);
      pendingIds.value = next;
    }
  }

  /**
   * 点赞/点踩单击语义：
   * - 当前已提交同评级 → 取消（DELETE）；
   * - 切换到另一评级 → 立即提交新评级（good 清空原因备注；bad 携带传入的原因/备注）。
   */
  async function toggleFeedback(
    messageId: string,
    rating: 'bad' | 'good',
    payload?: Omit<SetAiTurnFeedbackRequest, 'rating'>,
  ): Promise<boolean> {
    const message = targetOf(messageId);
    if (!canFeedback(message)) {
      return false;
    }
    if (message.feedback?.rating === rating) {
      return await clearFeedback(messageId);
    }
    return await setFeedback(messageId, {
      rating,
      reasonTags: payload?.reasonTags ?? [],
      comment: payload?.comment ?? null,
    });
  }

  function isPending(messageId: string): boolean {
    return pendingIds.value.has(messageId);
  }

  function clearError() {
    error.value = '';
  }

  return {
    pendingIds,
    error,
    notice,
    setFeedback,
    clearFeedback,
    toggleFeedback,
    isPending,
    clearError,
  };
}
