<script setup lang="ts">
import type { AiFeedbackReasonCode } from '@mud/contracts/ai';

import { nextTick, onMounted, ref } from 'vue';

import {
  AI_FEEDBACK_MAX_COMMENT_LENGTH,
  AI_FEEDBACK_MAX_REASON_TAGS,
  AI_FEEDBACK_REASONS,
  isAiFeedbackReasonCode,
} from '@mud/contracts/ai';

/**
 * 点踩原因浮层（FR-3）：本地只维护草稿，落库由父级统一提交。
 * 打开即聚焦第一个原因标签，Esc / 点击外部由父级的全局监听关闭。
 */
const props = withDefaults(
  defineProps<{
    initialComment?: string;
    /** 再次编辑已有反馈时的初始选中（FR-3.4） */
    initialTags?: string[];
    maxLength?: number;
    maxTags?: number;
  }>(),
  {
    initialTags: () => [],
    initialComment: '',
    maxTags: AI_FEEDBACK_MAX_REASON_TAGS,
    maxLength: AI_FEEDBACK_MAX_COMMENT_LENGTH,
  },
);

const emit = defineEmits<{
  cancel: [];
  submit: [tags: string[], comment: null | string];
}>();

const rootRef = ref<HTMLElement>();
const tags = ref<string[]>(
  [...props.initialTags].filter(isAiFeedbackReasonCode),
);
const comment = ref(props.initialComment);
const commentError = ref('');

function toggleTag(code: AiFeedbackReasonCode) {
  if (tags.value.includes(code)) {
    tags.value = tags.value.filter((tag) => tag !== code);
    return;
  }
  if (tags.value.length >= props.maxTags) {
    return;
  }
  tags.value = [...tags.value, code];
}

function onInput(event: Event) {
  const value = (event.target as HTMLTextAreaElement).value;
  comment.value = value;
  commentError.value =
    value.length > props.maxLength ? `备注不能超过 ${props.maxLength} 字` : '';
}

function submit() {
  const text = comment.value.trim();
  if (text.length > props.maxLength) {
    commentError.value = `备注不能超过 ${props.maxLength} 字`;
    return;
  }
  emit('submit', [...tags.value], text ? text : null);
}

onMounted(() => {
  void nextTick(() => {
    rootRef.value
      ?.querySelector<HTMLElement>('button[role="checkbox"]')
      ?.focus();
  });
});
</script>

<template>
  <div
    ref="rootRef"
    class="bg-card border-border absolute right-0 z-20 mt-1 w-[min(20rem,80vw)] rounded-lg border p-3 shadow-md"
    role="dialog"
    aria-label="哪里不满意？"
  >
    <div class="text-foreground mb-2 text-sm font-medium">哪里不满意？</div>
    <div class="flex flex-wrap gap-1.5" role="group" aria-label="不满意原因">
      <button
        v-for="option of AI_FEEDBACK_REASONS"
        :key="option.code"
        class="border-border rounded-full border px-2 py-1 text-xs transition-colors disabled:cursor-not-allowed disabled:opacity-40"
        type="button"
        role="checkbox"
        :aria-checked="tags.includes(option.code)"
        :class="
          tags.includes(option.code)
            ? 'bg-primary text-primary-foreground border-primary'
            : 'hover:border-primary text-default'
        "
        :disabled="!tags.includes(option.code) && tags.length >= maxTags"
        @click="toggleTag(option.code)"
      >
        {{ option.label }}
      </button>
    </div>
    <textarea
      class="border-border bg-background text-foreground mt-2 h-20 w-full resize-none rounded border p-2 text-xs"
      :class="commentError ? 'border-destructive' : ''"
      aria-label="补充说明"
      placeholder="补充说明（选填）"
      :value="comment"
      @input="onInput"
    ></textarea>
    <div
      class="mt-1 flex items-center justify-between text-xs"
      :class="commentError ? 'text-destructive' : 'text-muted-foreground'"
    >
      <span>{{ commentError || `最多 ${maxTags} 个原因标签` }}</span>
      <span>{{ comment.length }}/{{ maxLength }}</span>
    </div>
    <div class="mt-2 flex justify-end gap-2">
      <button
        class="border-border text-foreground rounded border px-3 py-1 text-xs"
        type="button"
        @click="emit('cancel')"
      >
        取消
      </button>
      <button
        class="bg-primary text-primary-foreground rounded px-3 py-1 text-xs disabled:cursor-not-allowed disabled:opacity-50"
        type="button"
        :disabled="!!commentError"
        @click="submit"
      >
        提交反馈
      </button>
    </div>
  </div>
</template>
