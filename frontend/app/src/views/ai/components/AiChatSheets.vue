<script setup lang="ts">
import type { AiChatBubble } from '@mud/core/ai';

import type { AiChatMenuEntry } from './use-ai-chat-panels';

import MudSheet from '@/components/MudSheet.vue';
import { $t as t } from '@/locales';
import {
  AI_FEEDBACK_MAX_COMMENT_LENGTH,
  AI_FEEDBACK_MAX_REASON_TAGS,
  AI_FEEDBACK_REASONS,
} from '@mud/contracts/ai';

import { aiChatMenuLabelOf } from './use-ai-chat-panels';

/**
 * 底部弹层集合：更多菜单 / 点踩原因 / 消息详情。
 * 只渲染上抛事件，草稿与开关状态由父级持有。
 */
defineProps<{
  detailBubble: AiChatBubble | undefined;
  detailRows: { label: string; value: string }[];
  /** 降级提示（「已从 X 降级为 Y」） */
  detailTip: string;
  draftComment: string;
  draftCommentError: string;
  draftTags: string[];
  feedbackBubble: AiChatBubble | undefined;
  menuBubble: AiChatBubble | undefined;
  menuEntries: AiChatMenuEntry[];
}>();

const emit = defineEmits<{
  cancelFeedback: [];
  closeDetail: [];
  closeMenu: [];
  commentInput: [event: Event];
  selectMenu: [entry: AiChatMenuEntry];
  submitFeedback: [];
  toggleTag: [code: string];
}>();
</script>

<template>
  <!-- 更多菜单（底部 ActionSheet，避免 hover 依赖） -->
  <MudSheet
    :model-value="Boolean(menuBubble)"
    :title="t('pages.app.ai.message.moreAria')"
    @update:model-value="emit('closeMenu')"
  >
    <div v-if="menuBubble" class="ai-menu">
      <button
        v-for="entry in menuEntries"
        :key="entry"
        class="ai-menu__item"
        type="button"
        @click="emit('selectMenu', entry)"
      >
        {{ aiChatMenuLabelOf(entry) }}
      </button>
    </div>
  </MudSheet>

  <!-- 点踩原因弹层（只在提交时落库，取消即撤销选中） -->
  <MudSheet
    :model-value="Boolean(feedbackBubble)"
    :title="t('pages.app.ai.message.feedbackTitle')"
    @update:model-value="emit('cancelFeedback')"
  >
    <div v-if="feedbackBubble" class="ai-feedback">
      <div
        class="ai-feedback__tags"
        role="group"
        :aria-label="t('pages.app.ai.message.feedbackTitle')"
      >
        <button
          v-for="option of AI_FEEDBACK_REASONS"
          :key="option.code"
          class="ai-feedback__tag"
          :class="{ 'is-active': draftTags.includes(option.code) }"
          role="checkbox"
          :aria-checked="draftTags.includes(option.code)"
          :disabled="
            !draftTags.includes(option.code) &&
            draftTags.length >= AI_FEEDBACK_MAX_REASON_TAGS
          "
          type="button"
          @click="emit('toggleTag', option.code)"
        >
          {{ option.label }}
        </button>
      </div>
      <textarea
        class="ai-feedback__input"
        :class="{ 'is-error': draftCommentError }"
        :placeholder="t('pages.app.ai.message.commentPlaceholder')"
        :value="draftComment"
        :aria-label="t('pages.app.ai.message.commentPlaceholder')"
        @input="emit('commentInput', $event)"
      ></textarea>
      <div class="ai-feedback__foot">
        <span :class="{ 'is-error': draftCommentError }">
          {{
            draftCommentError ||
            t('pages.app.ai.message.maxTagsHint', {
              max: AI_FEEDBACK_MAX_REASON_TAGS,
            })
          }}
        </span>
        <span
          >{{ draftComment.length }}/{{ AI_FEEDBACK_MAX_COMMENT_LENGTH }}</span
        >
      </div>
      <div class="ai-feedback__actions">
        <button
          class="ai-feedback__btn"
          type="button"
          @click="emit('cancelFeedback')"
        >
          {{ t('pages.app.common.cancel') }}
        </button>
        <button
          class="ai-feedback__btn is-primary"
          :disabled="Boolean(draftCommentError)"
          type="button"
          @click="emit('submitFeedback')"
        >
          {{ t('pages.app.ai.message.submitFeedback') }}
        </button>
      </div>
    </div>
  </MudSheet>

  <!-- 消息详情弹层（FR-5.3） -->
  <MudSheet
    :model-value="Boolean(detailBubble)"
    :title="t('pages.app.ai.message.detailTitle')"
    @update:model-value="emit('closeDetail')"
  >
    <dl v-if="detailBubble" class="ai-detail">
      <div v-for="row of detailRows" :key="row.label" class="ai-detail__row">
        <dt class="ai-detail__label">{{ row.label }}</dt>
        <dd class="ai-detail__value">{{ row.value }}</dd>
      </div>
      <p v-if="detailTip" class="ai-detail__tip" :title="detailTip">
        {{ detailTip }}
      </p>
    </dl>
  </MudSheet>
</template>
