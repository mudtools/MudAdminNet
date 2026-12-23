<script setup lang="ts">
/**
 * 输入框旁的上下文用量（FR-5.2）：百分比 + 进度条 + 压缩标记。
 * 仅在有会话且已有用量数据时由父级渲染。
 */
defineProps<{
  compacted?: boolean;
  percent: number;
}>();
</script>

<template>
  <span class="flex shrink-0 items-center gap-1">
    <span>上下文 {{ Math.round(percent * 100) }}%</span>
    <span class="bg-muted inline-block h-1 w-16 overflow-hidden rounded">
      <span
        class="block h-full rounded"
        :class="percent >= 1 ? 'bg-destructive' : 'bg-primary'"
        :style="{ width: `${Math.min(100, Math.round(percent * 100))}%` }"
      />
    </span>
    <span v-if="compacted">已压缩</span>
  </span>
</template>
