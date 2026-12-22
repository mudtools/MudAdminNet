<script setup lang="ts">
/**
 * 引用角标悬浮卡：鼠标/键盘聚焦正文 [k] 角标时浮出，展示该引用的
 * 来源、片段号、相关度与高亮片段，并提供「查看详情」入口。
 * 仅 hover 设备弹出（触屏由点击直接进详情），定位逻辑见模板内联样式。
 */
import type { AiChatCitation } from '@mud/contracts/ai';

import { computed, onBeforeUnmount, ref } from 'vue';

import { formatCitationScore } from '@mud/core/ai';
import { IconifyIcon } from '@mud/ui/icons';

import { copyText } from '../clipboard';
import HighlightedSnippet from './highlighted-snippet.vue';

const props = defineProps<{
  citation: AiChatCitation;
  /** 触发角标的屏幕矩形（fixed 定位基准） */
  rect: { bottom: number; left: number; top: number };
}>();
const emit = defineEmits<{ detail: [] }>();

const CARD_WIDTH = 340;

const style = computed(() => {
  const width = Math.min(CARD_WIDTH, window.innerWidth - 16);
  const left = Math.max(
    8,
    Math.min(props.rect.left, window.innerWidth - width - 8),
  );
  // 上方空间不足时改放角标下方；否则统一放上方并用 translateY 贴齐
  const below = props.rect.top < 260;
  return below
    ? {
        left: `${left}px`,
        top: `${props.rect.bottom + 8}px`,
        width: `${width}px`,
      }
    : {
        left: `${left}px`,
        top: `${props.rect.top - 8}px`,
        transform: 'translateY(-100%)',
        width: `${width}px`,
      };
});

const scoreText = computed(() => formatCitationScore(props.citation.score));

const copied = ref(false);
let copyResetTimer: number | undefined;

async function copySnippet() {
  try {
    await copyText(props.citation.snippet);
    copied.value = true;
  } catch {
    copied.value = false;
    return;
  }
  if (copyResetTimer !== undefined) {
    window.clearTimeout(copyResetTimer);
  }
  copyResetTimer = window.setTimeout(() => {
    copyResetTimer = undefined;
    copied.value = false;
  }, 1500);
}

onBeforeUnmount(() => {
  if (copyResetTimer !== undefined) {
    window.clearTimeout(copyResetTimer);
  }
});
</script>

<template>
  <div class="citation-hover-card" :style="style" role="tooltip">
    <div class="mb-1 flex items-center gap-2 text-xs">
      <span class="bg-primary/10 text-primary shrink-0 rounded px-1.5 py-0.5">
        {{ citation.knowledgeName }}
      </span>
      <span class="text-muted-foreground min-w-0 truncate">
        <span v-if="citation.documentCode" class="font-mono">{{
          citation.documentCode
        }}</span>
        <span v-if="citation.documentCode"> · </span>
        {{ citation.fileName }}
      </span>
    </div>
    <div class="text-muted-foreground mb-1 text-xs">
      片段 {{ citation.chunkNo }} · 原始相关度 {{ scoreText }}
    </div>
    <div
      class="max-h-[78px] overflow-y-auto rounded border border-amber-200/60 bg-amber-50/60 p-2 text-xs leading-5 break-words whitespace-pre-wrap dark:border-amber-500/30 dark:bg-amber-500/10"
    >
      <HighlightedSnippet
        :ranges="citation.highlightRanges"
        :text="citation.snippet"
      />
    </div>
    <div class="mt-1.5 flex items-center gap-3 text-xs">
      <button
        class="text-primary inline-flex cursor-pointer items-center gap-1 hover:underline"
        type="button"
        @click="emit('detail')"
      >
        <IconifyIcon class="size-3.5" icon="lucide:eye" />
        查看详情
      </button>
      <button
        class="text-primary inline-flex cursor-pointer items-center gap-1 hover:underline"
        type="button"
        @click="copySnippet"
      >
        <IconifyIcon
          :icon="copied ? 'lucide:check' : 'lucide:copy'"
          class="size-3.5"
        />
        {{ copied ? '已复制' : '复制' }}
      </button>
    </div>
  </div>
</template>

<style scoped>
.citation-hover-card {
  position: fixed;
  z-index: 3000;
  padding: 10px 12px;
  background: hsl(var(--background));
  border: 1px solid hsl(var(--border));
  border-radius: 10px;
  box-shadow:
    0 8px 24px rgb(0 0 0 / 12%),
    0 2px 6px rgb(0 0 0 / 8%);
}

/* 触屏不弹悬浮卡：点击角标直接进详情 */
@media (hover: none) {
  .citation-hover-card {
    display: none;
  }
}
</style>
