<script setup lang="ts">
import type { AiChatCompactionItem } from '@mud/contracts/ai';

import { computed, ref } from 'vue';

import { DownOutlined, ScissorOutlined, UpOutlined } from '@antdv-next/icons';

/**
 * 压缩记录时间线条目（PRD-23 T4）：
 * 会话上下文超过预算时，服务端把较早轮次折叠为摘要；此处按轮次位置展示
 * 「第 N 轮前的内容已压缩为摘要」，展开可见摘要原文，避免用户误以为历史丢失。
 */
const props = defineProps<{
  compaction: AiChatCompactionItem;
}>();

const expanded = ref(false);

const sourceText = computed(() =>
  props.compaction.source === 'Trigger' ? '手动触发' : '自动压缩',
);

function toggle() {
  expanded.value = !expanded.value;
}
</script>

<template>
  <div
    class="bg-muted/40 text-muted-foreground mx-auto flex w-full max-w-[640px] flex-col gap-1 rounded-lg px-3 py-2 text-xs"
  >
    <div class="flex items-center gap-1.5">
      <ScissorOutlined class="shrink-0" />
      <span class="min-w-0 flex-1 truncate">
        第 {{ compaction.throughSeq }} 轮前的内容已压缩为摘要（{{
          sourceText
        }}）
      </span>
      <button
        class="text-primary flex shrink-0 items-center gap-0.5"
        type="button"
        :aria-expanded="expanded"
        @click="toggle"
      >
        {{ expanded ? '收起' : '展开摘要' }}
        <UpOutlined v-if="expanded" />
        <DownOutlined v-else />
      </button>
    </div>
    <p
      v-if="expanded"
      class="border-border/60 text-foreground/80 border-t pt-1.5 whitespace-pre-wrap"
    >
      {{ compaction.summary }}
    </p>
  </div>
</template>
