<script setup lang="ts">
import type { AiChatBubble } from '@mud/core/ai';

import type { AiChatMenuEntry } from './use-ai-chat-panels';

import { Icon } from '@/adapters/mobile-ui';
import { $t as t } from '@/locales';

/**
 * 单条气泡的操作区（FR-1/FR-3/FR-4）：复制 / 编辑 / 赞 / 踩 / 更多。
 * 纯展示 + 事件上抛，状态由父级与 use-ai-chat-panels 持有。
 */
const props = defineProps<{
  bubble: AiChatBubble;
  /** 是否可编辑重发（最后一条用户消息且非流式） */
  editable: boolean;
  editDraft: string;
  /** 是否处于编辑态（渲染保存/取消按钮） */
  editing: boolean;
  /** 赞/踩不可交互（流式中 / 请求中 / 无 seq） */
  feedbackDisabled: boolean;
  /** 点踩原因浮层是否打开（决定「踩」的 aria 文案） */
  feedbackOpen: boolean;
  menuEntries: AiChatMenuEntry[];
  /** 更多菜单是否打开 */
  menuOpen: boolean;
  /** 已提交反馈的评级；null 表示未反馈 */
  rating: 'bad' | 'good' | null;
  /** 注册触发按钮元素，供浮层关闭后焦点回归（FR-9.2） */
  registerTrigger: (key: string, el: unknown) => void;
}>();

const emit = defineEmits<{
  cancelEdit: [];
  copy: [];
  dislike: [];
  edit: [];
  like: [];
  saveEdit: [];
  toggleMore: [];
  'update:editDraft': [value: string];
}>();

function triggerRef(key: string) {
  return (el: unknown) => props.registerTrigger(key, el);
}
</script>

<template>
  <div class="ai-bubble__actions">
    <button
      class="ai-bubble__btn"
      :aria-label="
        bubble.role === 'user'
          ? t('pages.app.ai.message.copyQuestionAria')
          : t('pages.app.ai.message.copyAnswerAria')
      "
      :title="
        bubble.role === 'user'
          ? t('pages.app.ai.message.copyQuestionAria')
          : t('pages.app.ai.message.copyAnswerAria')
      "
      :disabled="!bubble.content"
      type="button"
      @click="emit('copy')"
    >
      <Icon name="description" size="14" />
      {{ t('pages.app.ai.message.copy') }}
    </button>
    <button
      v-if="bubble.role === 'user' && editable"
      class="ai-bubble__btn"
      type="button"
      :aria-label="t('pages.app.ai.message.editAria')"
      @click="emit('edit')"
    >
      <Icon name="edit" size="14" />
      {{ t('pages.app.ai.message.edit') }}
    </button>

    <template v-if="bubble.role === 'assistant'">
      <button
        class="ai-bubble__btn"
        :aria-label="
          rating === 'good'
            ? t('pages.app.ai.message.cancelLikeAria')
            : t('pages.app.ai.message.likeAria')
        "
        :title="
          rating === 'good'
            ? t('pages.app.ai.message.cancelLikeAria')
            : t('pages.app.ai.message.likeAria')
        "
        :aria-pressed="rating === 'good'"
        :class="{ 'ai-bubble__btn--active': rating === 'good' }"
        :disabled="feedbackDisabled"
        type="button"
        @click="emit('like')"
      >
        <Icon name="good-job-o" size="14" />
        {{ t('pages.app.ai.message.likeAria') }}
      </button>
      <button
        class="ai-bubble__btn"
        :ref="triggerRef(`${bubble.id}:dislike`)"
        :aria-label="
          feedbackOpen
            ? t('pages.app.ai.message.submitDislikeAria')
            : rating === 'bad'
              ? t('pages.app.ai.message.cancelDislikeAria')
              : t('pages.app.ai.message.dislikeAria')
        "
        :title="
          feedbackOpen
            ? t('pages.app.ai.message.submitDislikeAria')
            : rating === 'bad'
              ? t('pages.app.ai.message.cancelDislikeAria')
              : t('pages.app.ai.message.dislikeAria')
        "
        :aria-pressed="feedbackOpen || rating === 'bad'"
        :class="{ 'ai-bubble__btn--active': feedbackOpen || rating === 'bad' }"
        :disabled="feedbackDisabled"
        type="button"
        @click="emit('dislike')"
      >
        <Icon name="good-job-o" size="14" class="ai-bubble__btn-icon--flip" />
        {{ t('pages.app.ai.message.dislikeAria') }}
      </button>
      <button
        v-if="menuEntries.length"
        class="ai-bubble__btn"
        :ref="triggerRef(`${bubble.id}:more`)"
        :aria-label="t('pages.app.ai.message.moreAria')"
        :title="t('pages.app.ai.message.moreAria')"
        :aria-expanded="menuOpen"
        aria-haspopup="menu"
        type="button"
        @click="emit('toggleMore')"
      >
        <Icon name="ellipsis" size="14" />
        {{ t('pages.app.ai.message.moreAria') }}
      </button>
    </template>

    <template v-if="editing">
      <button
        class="ai-bubble__btn ai-bubble__btn--primary"
        type="button"
        @click="emit('saveEdit')"
      >
        {{ t('pages.app.ai.message.editSave') }}
      </button>
      <button class="ai-bubble__btn" type="button" @click="emit('cancelEdit')">
        {{ t('pages.app.ai.message.editCancel') }}
      </button>
    </template>
  </div>
</template>
