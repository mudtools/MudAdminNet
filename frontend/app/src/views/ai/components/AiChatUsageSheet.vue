<script setup lang="ts">
import type { AiContextUsage } from '@mud/contracts/ai';

import MudEmptyState from '@/components/MudEmptyState.vue';
import MudSheet from '@/components/MudSheet.vue';

defineProps<{
  modelValue: boolean;
  percent: number;
  remainPercent: number;
  usage?: AiContextUsage | null;
}>();

const emit = defineEmits<{ 'update:modelValue': [value: boolean] }>();
</script>

<template>
  <MudSheet
    :model-value="modelValue"
    title="上下文用量"
    @update:model-value="emit('update:modelValue', $event)"
  >
    <div v-if="usage" class="ai-usage-detail">
      <p class="ai-usage-detail__row">
        已用约 {{ usage.usedTokens }} tokens（估算）
      </p>
      <p class="ai-usage-detail__row">
        预算占用 {{ percent }}%，剩余 {{ remainPercent }}%
      </p>
      <p class="ai-usage-detail__row">
        预算上限 {{ usage.budgetTokens }} 字符（与历史裁剪同一口径）
      </p>
      <p v-if="usage.compacted" class="ai-usage-detail__hint">
        历史已裁剪，摘要占用 {{ usage.summaryTokens }} tokens。
      </p>
      <p v-if="percent >= 95" class="ai-usage-detail__hint is-danger">
        上下文接近上限，建议开启新会话。
      </p>
    </div>
    <MudEmptyState
      v-else
      description="发送第一条消息后可查看上下文用量。"
      icon="chart-trending-o"
      title="暂无用量数据"
    />
  </MudSheet>
</template>
