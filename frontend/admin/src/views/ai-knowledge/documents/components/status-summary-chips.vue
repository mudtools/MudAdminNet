<script setup lang="ts">
import type { SummaryChip } from '../composables/use-ops-summary';

import { Tag, Tooltip } from 'antdv-next';

defineProps<{
  chips: SummaryChip[];
  total: null | number;
}>();

const emit = defineEmits<{ select: [chip: SummaryChip] }>();
</script>

<template>
  <div
    class="summary-status flex shrink-0 flex-wrap items-center gap-2 px-1 text-sm"
  >
    <span class="text-muted-foreground inline-flex items-center gap-1.5">
      <span class="icon-[lucide--files] size-4"></span>
      {{
        $t('pages.ai.knowledge.opsSummaryTotal', {
          count: total ?? 0,
        })
      }}
    </span>
    <Tooltip v-for="chip in chips" :key="chip.key" :title="chip.tip">
      <Tag
        :color="chip.color"
        :class="chip.action ? 'cursor-pointer' : ''"
        @click="emit('select', chip)"
      >
        <span class="size-3.5" :class="chip.icon"></span>
        {{ $t(`pages.ai.knowledge.${chip.labelKey}`) }}
        <span class="font-semibold tabular-nums">{{ chip.value }}</span>
      </Tag>
    </Tooltip>
  </div>
</template>
