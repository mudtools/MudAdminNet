<script setup lang="ts">
import type { AiToolItem } from '@/api/ai/tool/model';
import type { CardActionItem } from '@mud/ui/business/entity-card';

import type { ToolFilterState } from './tool-filter';

import { computed } from 'vue';

import { CardViewPanel } from '@mud/ui/business/card-view-panel';
import { useI18n } from '@mud/ui/locales';
import { Empty } from 'antdv-next';

import AiToolCard from './ai-tool-card.vue';
import { shouldGroupToolCards, toolGroupKey } from './tool-filter';
import { categoryLabel } from './tool-labels';

defineOptions({ name: 'ToolCardGrid' });

const props = defineProps<{
  actionsFor: (row: AiToolItem) => CardActionItem[];
  canEdit: boolean;
  filtered: boolean;
  filteredPending: number;
  filteredTotal: number;
  filters: ToolFilterState;
  groupCounts: Record<string, number>;
  isSelected: (key: number | string) => boolean;
  pageNum: number;
  pageSize: number;
  refreshing: boolean;
  rows: AiToolItem[];
  status: 'error' | 'loading' | 'success';
  total: number;
}>();

const emit = defineEmits<{
  cleanInvalid: [record: AiToolItem];
  clearFilters: [];
  detail: [record: AiToolItem];
  retry: [];
  toggleSelect: [toolKey: string, checked: boolean];
  'update:pageNum': [page: number];
  'update:pageSize': [size: number];
}>();

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

const groupingEnabled = computed(() => shouldGroupToolCards(props.filters));

function groupKeyOf(item: AiToolItem) {
  return toolGroupKey(item, props.filters.category);
}

function groupLabelOf(item: AiToolItem) {
  if (props.filters.category === 'mcp') {
    return item.groupName || t('pages.ai.tool.drawer.noGroup');
  }
  return categoryLabel(t, item.categoryCode);
}

function groupCountOf(item: AiToolItem) {
  return props.groupCounts[groupKeyOf(item)] ?? 0;
}

function showGroupHeader(record: AiToolItem, index: number) {
  if (!groupingEnabled.value) {
    return false;
  }
  if (index === 0) {
    return true;
  }
  const previous = props.rows[index - 1];
  return !previous || groupKeyOf(previous) !== groupKeyOf(record);
}
</script>

<template>
  <CardViewPanel
    :empty-text="$t('pages.ai.tool.page.empty')"
    :error-message="
      rows.length > 0
        ? $t('pages.ai.tool.page.refreshFailed')
        : $t('pages.ai.tool.page.loadFailed')
    "
    :filtered="filtered"
    :page-num="pageNum"
    :page-size="pageSize"
    :refreshing="refreshing"
    row-key="toolKey"
    :rows="rows"
    :status="status"
    :total="total"
    @clear-filters="emit('clearFilters')"
    @retry="emit('retry')"
    @update:page-num="emit('update:pageNum', $event)"
    @update:page-size="emit('update:pageSize', $event)"
  >
    <template #header>
      <div
        class="text-muted-foreground text-xs"
        data-testid="tool-result-summary"
      >
        {{
          $t('pages.ai.tool.filter.resultSummary', {
            pending: filteredPending,
            total: filteredTotal,
          })
        }}
      </div>
    </template>
    <template #empty>
      <Empty
        :description="
          filtered
            ? $t('pages.common.noFilteredResults')
            : $t('pages.ai.tool.page.emptyHint')
        "
      />
    </template>
    <template #default="{ record, index }">
      <div
        v-if="showGroupHeader(record, index)"
        class="text-muted-foreground flex items-center gap-2 pt-1 text-xs font-medium"
        :data-group-header="groupKeyOf(record)"
        style="grid-column: 1 / -1"
      >
        <span>{{ groupLabelOf(record) }}</span>
        <span>({{ groupCountOf(record) }})</span>
      </div>
      <AiToolCard
        :actions="actionsFor(record)"
        :can-select="canEdit && record.requiresGrant"
        :record="record"
        :selected="isSelected(record.toolKey)"
        @clean-invalid="emit('cleanInvalid', record)"
        @detail="emit('detail', record)"
        @toggle-select="
          (key, checked) => emit('toggleSelect', key, Boolean(checked))
        "
      />
    </template>
  </CardViewPanel>
</template>
