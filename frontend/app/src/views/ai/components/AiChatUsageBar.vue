<script setup lang="ts">
import { $t as t } from '@/locales';

/** 上下文用量入口：从 header 移到输入区上方，与 PC 端口径一致 */
defineProps<{
  percent: number;
  tone: string;
  visible: boolean;
}>();

const emit = defineEmits<{ open: [] }>();
</script>

<template>
  <button
    v-if="visible"
    class="ai-usage-bar"
    :class="tone"
    type="button"
    @click="emit('open')"
  >
    {{ t('pages.app.ai.header.contextUsage', { percent }) }}
  </button>
</template>

<style scoped>
.ai-usage-bar {
  display: inline-flex;
  flex: 0 0 auto;
  align-items: center;
  margin-bottom: var(--mud-space-1);
  font-size: var(--mud-font-size-xs);
  color: var(--mud-color-text-secondary);
  background: none;
  border: 0;
  border-radius: var(--mud-radius-md);
}

.ai-usage-bar.is-warning {
  color: var(--mud-color-warning-text);
}

.ai-usage-bar.is-danger {
  color: var(--mud-color-danger-text);
}
</style>
