import type { SetAiTurnFeedbackRequest } from '@mud/contracts/ai';
import type { AiChatBubble } from '@mud/core/ai';

import { computed, ref } from 'vue';

import { $t as t } from '@/locales';
import {
  AI_FEEDBACK_MAX_COMMENT_LENGTH,
  AI_FEEDBACK_MAX_REASON_TAGS,
  isAiFeedbackReasonCode,
} from '@mud/contracts/ai';
import { buildCitationCopyText } from '@mud/core/ai';

import { copyWithFeedback } from '../composables/ai-clipboard';

export type AiChatMenuEntry =
  'copy-citation' | 'detail' | 'regenerate' | 'save-document';

/** 更多菜单的展示名（模板与弹层共用） */
export function aiChatMenuLabelOf(entry: AiChatMenuEntry) {
  const key = {
    'copy-citation': 'copyCitation',
    detail: 'detailAria',
    regenerate: 'regenerate',
    'save-document': 'saveAsDocument',
  }[entry];
  return t(`pages.app.ai.message.${key}`);
}

export interface AiChatPanelEvents {
  clearFeedback: (messageId: string) => void;
  feedback: (messageId: string, payload: SetAiTurnFeedbackRequest) => void;
  regenerate: () => void;
  saveDocument: (bubble: AiChatBubble) => void;
}

export interface AiChatPanelsDeps {
  canSaveDocument: () => boolean;
  /** 浮层关闭后把焦点还给触发按钮（FR-9.2） */
  focusTrigger: (key: string) => void;
  hasDetail: (bubble: AiChatBubble) => boolean;
  isLastAssistant: (bubble: AiChatBubble) => boolean;
  messages: () => AiChatBubble[];
  pendingFor?: () => ((messageId: string) => boolean) | undefined;
  streaming: () => boolean;
}

/**
 * 移动端三类底部弹层（更多菜单 / 点踩原因 / 消息详情）的开关与反馈状态机。
 * 口径与 PC 一致（§7.1）：赞单击即提交，踩首次仅展开、编辑态再踩提交纯 bad。
 */
export function useAiChatPanels(
  deps: AiChatPanelsDeps,
  events: AiChatPanelEvents,
) {
  const menuFor = ref('');
  const feedbackFor = ref('');
  const detailFor = ref('');
  /**
   * 最近一次打开浮层的触发键：关闭时把焦点还给它（FR-9.2）。
   * 与 PC 的 lastTrigger 同口径——详情既可从「更多」进入，也可从元信息行进入。
   */
  let lastTriggerKey = '';

  const menuBubble = computed(() =>
    deps.messages().find((item) => item.id === menuFor.value),
  );
  const feedbackBubble = computed(() =>
    deps.messages().find((item) => item.id === feedbackFor.value),
  );
  const detailBubble = computed(() =>
    deps.messages().find((item) => item.id === detailFor.value),
  );

  function closeSheets() {
    const openId = detailFor.value || menuFor.value || feedbackFor.value;
    menuFor.value = '';
    feedbackFor.value = '';
    detailFor.value = '';
    if (openId) {
      deps.focusTrigger(lastTriggerKey || `${openId}:more`);
      lastTriggerKey = '';
    }
  }

  function menuEntriesOf(bubble: AiChatBubble): AiChatMenuEntry[] {
    const entries: AiChatMenuEntry[] = [];
    if (bubble.citations?.length) {
      entries.push('copy-citation');
    }
    if (deps.canSaveDocument() && bubble.content) {
      entries.push('save-document');
    }
    if (deps.isLastAssistant(bubble)) {
      entries.push('regenerate');
    }
    if (deps.hasDetail(bubble)) {
      entries.push('detail');
    }
    return entries;
  }

  function openMenu(bubble: AiChatBubble) {
    feedbackFor.value = '';
    detailFor.value = '';
    menuFor.value = bubble.id;
    lastTriggerKey = `${bubble.id}:more`;
  }

  function runMenuEntry(entry: AiChatMenuEntry) {
    const bubble = menuBubble.value;
    menuFor.value = '';
    if (!bubble) return;
    deps.focusTrigger(`${bubble.id}:more`);
    if (entry === 'copy-citation') {
      void copyWithFeedback(
        buildCitationCopyText(bubble.citations),
        t('pages.app.common.copied'),
      );
      return;
    }
    if (entry === 'save-document') {
      events.saveDocument(bubble);
      return;
    }
    if (entry === 'regenerate') {
      events.regenerate();
      return;
    }
    openDetail(bubble);
  }

  /** triggerKey：来源触发键；从「更多」进入时与 PC 一致仍归还「更多」。 */
  function openDetail(bubble: AiChatBubble, triggerKey?: string) {
    menuFor.value = '';
    feedbackFor.value = '';
    detailFor.value = bubble.id;
    lastTriggerKey = triggerKey || `${bubble.id}:more`;
  }

  /* ---------------- 赞 / 踩反馈 ---------------- */

  const committedFeedbackOf = (bubble: AiChatBubble) => bubble.feedback ?? null;

  function feedbackDisabledOf(bubble: AiChatBubble) {
    const pendingFor = deps.pendingFor?.();
    return (
      deps.streaming() ||
      pendingFor?.(bubble.id) === true ||
      !bubble.seq ||
      bubble.role !== 'assistant'
    );
  }

  function onLike(bubble: AiChatBubble) {
    if (feedbackDisabledOf(bubble)) return;
    if (committedFeedbackOf(bubble)?.rating === 'good') {
      events.clearFeedback(bubble.id);
      return;
    }
    events.feedback(bubble.id, {
      rating: 'good',
      reasonTags: [],
      comment: null,
    });
  }

  const draftTags = ref<string[]>([]);
  const draftComment = ref('');
  const draftCommentError = ref('');

  function openFeedback(bubble: AiChatBubble) {
    const existing = committedFeedbackOf(bubble);
    const isBad = existing?.rating === 'bad';
    draftTags.value = isBad
      ? existing.reasonTags.filter(isAiFeedbackReasonCode)
      : [];
    draftComment.value = isBad ? (existing.comment ?? '') : '';
    draftCommentError.value = '';
    menuFor.value = '';
    detailFor.value = '';
    feedbackFor.value = bubble.id;
    lastTriggerKey = `${bubble.id}:dislike`;
  }

  function onDislike(bubble: AiChatBubble) {
    if (feedbackDisabledOf(bubble)) return;
    // 编辑态中再次点击「踩」= 只点踩不填原因，直接提交（§7.1 口径）
    if (feedbackFor.value === bubble.id) {
      feedbackFor.value = '';
      events.feedback(bubble.id, {
        rating: 'bad',
        reasonTags: [],
        comment: null,
      });
      return;
    }
    if (committedFeedbackOf(bubble)?.rating === 'bad') {
      events.clearFeedback(bubble.id);
      return;
    }
    openFeedback(bubble);
  }

  function toggleTag(code: string) {
    if (!isAiFeedbackReasonCode(code)) return;
    if (draftTags.value.includes(code)) {
      draftTags.value = draftTags.value.filter((tag) => tag !== code);
      return;
    }
    if (draftTags.value.length >= AI_FEEDBACK_MAX_REASON_TAGS) return;
    draftTags.value = [...draftTags.value, code];
  }

  function onDraftCommentInput(event: Event) {
    const value = (event.target as HTMLTextAreaElement).value;
    draftComment.value = value;
    draftCommentError.value =
      value.length > AI_FEEDBACK_MAX_COMMENT_LENGTH
        ? t('pages.app.ai.message.commentOverLimit', {
            max: AI_FEEDBACK_MAX_COMMENT_LENGTH,
          })
        : '';
  }

  function submitFeedback() {
    const bubble = feedbackBubble.value;
    if (!bubble) return;
    const comment = draftComment.value.trim();
    if (comment.length > AI_FEEDBACK_MAX_COMMENT_LENGTH) {
      draftCommentError.value = t('pages.app.ai.message.commentOverLimit', {
        max: AI_FEEDBACK_MAX_COMMENT_LENGTH,
      });
      return;
    }
    const targetId = bubble.id;
    feedbackFor.value = '';
    deps.focusTrigger(`${targetId}:dislike`);
    events.feedback(targetId, {
      rating: 'bad',
      reasonTags: [...draftTags.value],
      comment: comment ? comment : null,
    });
  }

  function cancelFeedback() {
    const targetId = feedbackBubble.value?.id ?? '';
    feedbackFor.value = '';
    draftTags.value = [];
    draftComment.value = '';
    draftCommentError.value = '';
    if (targetId) deps.focusTrigger(`${targetId}:dislike`);
  }

  return {
    menuFor,
    feedbackFor,
    detailFor,
    menuBubble,
    feedbackBubble,
    detailBubble,
    closeSheets,
    menuEntriesOf,
    menuLabelOf: aiChatMenuLabelOf,
    openMenu,
    runMenuEntry,
    openDetail,
    committedFeedbackOf,
    feedbackDisabledOf,
    onLike,
    draftTags,
    draftComment,
    draftCommentError,
    onDislike,
    toggleTag,
    onDraftCommentInput,
    submitFeedback,
    cancelFeedback,
  };
}
