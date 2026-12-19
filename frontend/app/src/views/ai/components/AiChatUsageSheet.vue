<script setup lang="ts">
import type { AiContextUsage } from '@mud/contracts/ai';

import MudEmptyState from '@/components/MudEmptyState.vue';
import MudSheet from '@/components/MudSheet.vue';
import { $t as t } from '@/locales';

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
    :title="t('pages.app.ai.usage.title')"
    @update:model-value="emit('update:modelValue', $event)"
  >
    <div v-if="usage" class="ai-usage-detail">
      <p class="ai-usage-detail__row">
        {{ t('pages.app.ai.usage.used', { tokens: usage.usedTokens }) }}
      </p>
      <p class="ai-usage-detail__row">
        {{
          t('pages.app.ai.usage.budget', {
            percent,
            remain: remainPercent,
          })
        }}
      </p>
      <p class="ai-usage-detail__row">
        {{
          t('pages.app.ai.usage.budgetLimit', {
            limit: usage.budgetTokens,
          })
        }}
      </p>
      <p v-if="usage.compacted" class="ai-usage-detail__hint">
        {{
          t('pages.app.ai.usage.compacted', {
            tokens: usage.summaryTokens,
          })
        }}
      </p>
      <p v-if="percent >= 95" class="ai-usage-detail__hint is-danger">
        {{ t('pages.app.ai.usage.nearLimit') }}
      </p>
    </div>
    <MudEmptyState
      v-else
      :description="t('pages.app.ai.usage.emptyDescription')"
      icon="chart-trending-o"
      :title="t('pages.app.ai.usage.emptyTitle')"
    />
  </MudSheet>
</template>
