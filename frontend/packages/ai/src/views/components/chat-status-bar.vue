<script setup lang="ts">
import type { ChatStatusTone } from './chat-status';

import { computed, ref } from 'vue';

import {
  CloseOutlined,
  DownOutlined,
  ThunderboltOutlined,
  UpOutlined,
} from '@antdv-next/icons';
import { Spin } from 'antdv-next';

import { buildStatusEntries } from './chat-status';

/**
 * 消息区状态条（PRD-08 §6.3）：
 * 错误、一次性提示与处理阶段合并为一条，默认只显示最高优先级的一条，
 * 需要时展开查看全部阶段，避免多条横幅把消息区挤成窄缝。
 */
const props = defineProps<{
  error?: string;
  notice?: string;
  phases: string[];
  streaming: boolean;
}>();

const emit = defineEmits<{
  closeError: [];
  closeNotice: [];
}>();

const expanded = ref(false);

const entries = computed(() =>
  buildStatusEntries({
    error: props.error,
    notice: props.notice,
    phases: props.phases,
    streaming: props.streaming,
  }),
);

const primary = computed(() => entries.value[0]);
const expandable = computed(() => entries.value.length > 1);
const primaryTone = computed<ChatStatusTone>(
  () => primary.value?.tone ?? 'phase',
);

/** 主行可关闭的只有错误与一次性提示；阶段帧由下一轮自动清除 */
const closable = computed(
  () => primary.value?.tone === 'error' || primary.value?.tone === 'info',
);

/** 错误用危险色强调，阶段帧弱化为辅助色，提示保持正文色 */
const primaryClass = computed(() => {
  if (primary.value?.tone === 'error') {
    return 'text-destructive';
  }
  return primary.value?.tone === 'phase' ? 'text-muted-foreground' : '';
});

function toggle() {
  expanded.value = !expanded.value;
}

function close() {
  if (primary.value?.tone === 'error') {
    emit('closeError');
    return;
  }
  emit('closeNotice');
}
</script>

<template>
  <div
    v-if="entries.length > 0"
    class="chat-status-bar bg-card border-border shrink-0 rounded-lg border px-3 py-2 text-xs"
    :class="`chat-status-bar--${primaryTone}`"
  >
    <div class="flex min-w-0 items-center gap-2">
      <Spin v-if="streaming" size="small" />
      <ThunderboltOutlined v-else />
      <span
        class="min-w-0 flex-1 truncate"
        :class="primaryClass"
        :title="primary?.text"
      >
        {{ primary?.text }}
      </span>
      <button
        v-if="expandable"
        class="text-muted-foreground flex shrink-0 items-center gap-1"
        type="button"
        :aria-expanded="expanded"
        @click="toggle"
      >
        {{ expanded ? '收起' : `展开（${entries.length}）` }}
        <UpOutlined v-if="expanded" />
        <DownOutlined v-else />
      </button>
      <button
        v-if="closable"
        class="text-muted-foreground shrink-0"
        type="button"
        aria-label="关闭提示"
        @click="close"
      >
        <CloseOutlined />
      </button>
    </div>
    <ul
      v-if="expanded"
      class="chat-status-bar__list text-muted-foreground mt-1 space-y-1"
    >
      <li
        v-for="entry in entries"
        :key="entry.key"
        :class="`chat-status-bar__item--${entry.tone}`"
      >
        · {{ entry.text }}
      </li>
    </ul>
  </div>
</template>
