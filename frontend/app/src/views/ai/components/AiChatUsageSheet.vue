<script setup lang="ts">
import type { AiContextUsage } from '@mud/contracts/ai';

import { computed } from 'vue';

import MudEmptyState from '@/components/MudEmptyState.vue';
import MudSheet from '@/components/MudSheet.vue';
import { $t as t } from '@/locales';
import { formatCompactTokens, resolveContextUsageSegments } from '@mud/core/ai';

const props = defineProps<{
  modelValue: boolean;
  percent: number;
  remainPercent: number;
  usage?: AiContextUsage | null;
}>();

const emit = defineEmits<{ 'update:modelValue': [value: boolean] }>();

const segments = computed(() =>
  resolveContextUsageSegments(
    props.usage?.breakdown,
    props.usage?.budgetTokens ?? 0,
  ),
);

const categoryLabels = computed<Record<string, string>>(() => ({
  systemPrompt: t('pages.app.ai.usage.catSystemPrompt'),
  knowledge: t('pages.app.ai.usage.catKnowledge'),
  tools: t('pages.app.ai.usage.catTools'),
  mcp: t('pages.app.ai.usage.catMcp'),
  skills: t('pages.app.ai.usage.catSkills'),
  messages: t('pages.app.ai.usage.catMessages'),
}));
</script>

<template>
  <MudSheet
    :model-value="modelValue"
    :title="t('pages.app.ai.usage.title')"
    @update:model-value="emit('update:modelValue', $event)"
  >
    <div v-if="usage" class="ai-usage-detail">
      <div class="ai-usage-summary">
        <div class="ai-usage-summary__top">
          <span class="ai-usage-summary__label">
            {{ t('pages.app.ai.usage.title') }}
          </span>
          <span class="ai-usage-summary__percent">{{ percent }}%</span>
        </div>
        <p class="ai-usage-detail__row">
          {{
            t('pages.app.ai.usage.usedCompact', {
              used: formatCompactTokens(usage.usedTokens),
              budget: formatCompactTokens(usage.budgetTokens),
            })
          }}
        </p>
      </div>
      <div class="ai-usage-stack">
        <template v-if="segments.length">
          <span
            v-for="item in segments"
            :key="item.key"
            class="ai-usage-stack__seg"
            :style="{
              width: `${item.percent}%`,
              backgroundColor: item.color,
            }"
          />
        </template>
        <span
          v-else
          class="ai-usage-stack__seg"
          :style="{
            width: `${Math.min(100, percent)}%`,
            backgroundColor: 'var(--mud-color-primary)',
          }"
        />
      </div>
      <div v-if="segments.length" class="ai-usage-cats">
        <div v-for="item in segments" :key="item.key" class="ai-usage-cat">
          <span class="ai-usage-cat__label">
            <span
              class="ai-usage-cat__dot"
              :style="{ backgroundColor: item.color }"
            />
            <span>{{ categoryLabels[item.key] }}</span>
          </span>
          <span class="ai-usage-cat__tokens">
            ~{{ formatCompactTokens(item.tokens) }}
          </span>
        </div>
      </div>
      <p v-else class="ai-usage-detail__row ai-usage-detail__row--muted">
        {{ t('pages.app.ai.usage.breakdownPending') }}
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
            limit: formatCompactTokens(usage.budgetTokens),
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
      <p class="ai-usage-detail__note">
        {{ t('pages.app.ai.usage.estimateHint') }}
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
