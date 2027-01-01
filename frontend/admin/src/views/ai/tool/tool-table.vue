<script setup lang="ts">
import type { AiToolItem } from '@/api/ai/tool/model';
import type { CardActionItem } from '@mud/ui/business/entity-card';
import type { DualViewPageParams } from '@mud/ui/grid/use-dual-view-list';
import type {
  VxeGridInstance,
  VxeGridListeners,
  VxeGridProps,
} from 'vxe-table';

import type { ToolFilterState } from './tool-filter';

import { nextTick, useTemplateRef } from 'vue';

import { withDefaultVxeGridOptions } from '@/components/vxe-table';
import { CardActions, TagOverflowGroup } from '@mud/ui/business/entity-card';
import { tablePagerDefaults } from '@mud/ui/grid/use-dual-view-list';
import { IconifyIcon } from '@mud/ui/icons';
import { useI18n } from '@mud/ui/locales';
import { useClipboard } from '@vueuse/core';
import { Space, Spin, Tag } from 'antdv-next';
import { VxeGrid } from 'vxe-table';

import { columns } from './data';
import { hasVisibleToolActions } from './tool-actions';
import { activeRoleCount, invalidRoleGrants } from './tool-filter';
import { categoryLabel, roleGrantLabel } from './tool-labels';

defineOptions({ name: 'ToolTable' });

const props = defineProps<{
  actionsFor: (row: AiToolItem) => CardActionItem[];
  canEdit: boolean;
  filteredPending: number;
  filteredTotal: number;
  filters: ToolFilterState;
  getLocalPage: (
    page: DualViewPageParams,
  ) => Promise<{ rows: AiToolItem[]; total: number }>;
  isSelected: (key: number | string) => boolean;
  onError: (caught: unknown) => void;
  onPageChange: (page: DualViewPageParams) => void;
  toggleSelection: (key: number | string, checked: boolean) => void;
}>();

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};
const { copy } = useClipboard({ legacy: true });
const gridRef = useTemplateRef<VxeGridInstance<AiToolItem>>('gridRef');

const gridColumns: VxeGridProps['columns'] = props.canEdit
  ? [{ type: 'checkbox', width: 48 }, ...(columns ?? [])]
  : (columns ?? []);

const gridOptions = withDefaultVxeGridOptions<AiToolItem>({
  checkboxConfig: { highlight: true, reserve: true },
  columns: gridColumns,
  height: 'auto',
  id: 'system-ai-tool-index',
  keepSource: true,
  pagerConfig: { ...tablePagerDefaults },
  proxyConfig: {
    ajax: {
      querySuccess: () => {
        void nextTick(syncCheckboxFromSelection);
      },
      query: async ({ page: current }) => {
        try {
          const resp = await props.getLocalPage({
            pageNum: current.currentPage,
            pageSize: current.pageSize,
          });
          props.onPageChange({
            pageNum: current.currentPage,
            pageSize: current.pageSize,
          });
          return resp;
        } catch (caught) {
          props.onError(caught);
          return { rows: [], total: 0 };
        }
      },
    },
    showLoading: false,
  },
  rowConfig: { keyField: 'toolKey' },
  toolbarConfig: { slots: { buttons: 'toolbar-left' } },
});

const gridEvents: VxeGridListeners = {
  checkboxAll: (params: { records?: AiToolItem[] }) => {
    const pageRows = (gridRef.value?.getData() ?? []) as AiToolItem[];
    const checked = new Set((params.records ?? []).map((row) => row.toolKey));
    for (const row of pageRows) {
      props.toggleSelection(row.toolKey, checked.has(row.toolKey));
    }
  },
  checkboxChange: (params: { checked?: boolean; row?: AiToolItem }) => {
    if (params?.row) {
      props.toggleSelection(params.row.toolKey, Boolean(params.checked));
    }
  },
};

function syncCheckboxFromSelection() {
  const table = gridRef.value;
  if (!table) {
    return;
  }
  for (const row of (table.getData() ?? []) as AiToolItem[]) {
    table.setCheckboxRow(row, props.isSelected(row.toolKey));
  }
}

function clearCheckboxes() {
  gridRef.value?.clearCheckboxRow?.();
  gridRef.value?.clearCheckboxReserve?.();
}

async function queryAtPage(
  values: Record<string, any>,
  target: DualViewPageParams,
) {
  const grid = gridRef.value;
  if (!grid) {
    return;
  }
  await grid.setPageSize(target.pageSize);
  await grid.setCurrentPage(target.pageNum);
  await grid.commitProxy('query', values);
}

async function refresh(values?: Record<string, any>) {
  await gridRef.value?.commitProxy('query', values ?? { ...props.filters });
}

async function search(values?: Record<string, any>) {
  await gridRef.value?.commitProxy('reload', values ?? { ...props.filters });
}

function getPage(): DualViewPageParams | undefined {
  const grid = gridRef.value;
  return grid
    ? { pageNum: grid.getCurrentPage(), pageSize: grid.getPageSize() }
    : undefined;
}

function handlePageChange(params: { currentPage: number; pageSize: number }) {
  props.onPageChange({
    pageNum: params.currentPage,
    pageSize: params.pageSize,
  });
}

function rowRoleTags(row: AiToolItem) {
  return (row.roleGrants ?? []).map((grant) => ({
    color: grant.state === 'enabled' ? undefined : 'orange',
    key: `${grant.roleId}-${grant.state}`,
    label: roleGrantLabel(t, grant),
  }));
}

async function copyToolIdentifier(name: string) {
  try {
    await copy(name);
    window.message.success(t('pages.ai.tool.card.copied'));
  } catch {
    window.message.error(t('pages.ai.tool.card.copyFailed'));
  }
}

defineExpose({
  clearCheckboxes,
  getPage,
  queryAtPage,
  refresh,
  search,
});
</script>

<template>
  <VxeGrid
    ref="gridRef"
    v-bind="gridOptions"
    v-on="gridEvents"
    class="pt-0 pb-2"
    @page-change="handlePageChange"
  >
    <template #toolbar-left>
      <div class="flex items-center gap-3">
        <div class="text-[16px] font-medium">
          {{ $t('pages.ai.tool.title') }}
        </div>
        <span
          class="text-muted-foreground text-xs"
          data-testid="tool-result-summary"
        >
          {{
            $t('pages.ai.tool.filter.resultSummary', {
              pending: filteredPending,
              total: filteredTotal,
            })
          }}
        </span>
      </div>
    </template>
    <template #toolName="{ row }">
      <div class="flex flex-col">
        <span class="truncate">{{ row.displayName }}</span>
        <span
          v-if="row.groupName"
          class="text-muted-foreground truncate text-xs"
        >
          {{ row.groupName }}
        </span>
      </div>
    </template>
    <template #toolIdentifier="{ row }">
      <span class="inline-flex items-center gap-1">
        <span class="font-mono text-xs">{{ row.name }}</span>
        <button
          class="text-muted-foreground hover:text-foreground inline-flex cursor-pointer items-center"
          :aria-label="$t('pages.ai.tool.card.copyIdentifier')"
          type="button"
          @click="copyToolIdentifier(row.name)"
        >
          <IconifyIcon class="size-3.5" icon="lucide:copy" />
        </button>
      </span>
    </template>
    <template #source="{ row }">
      <Tag>{{ categoryLabel(t, row.categoryCode) }}</Tag>
    </template>
    <template #grantPolicy="{ row }">
      <Tag>
        {{
          row.requiresGrant
            ? $t('pages.ai.tool.table.policyRole')
            : $t('pages.ai.tool.table.policyFree')
        }}
      </Tag>
    </template>
    <template #roles="{ row }">
      <span v-if="!row.requiresGrant" class="text-muted-foreground">
        {{ $t('pages.ai.tool.table.none') }}
      </span>
      <div v-else class="flex flex-wrap items-center gap-1.5">
        <span class="text-xs">
          {{
            activeRoleCount(row) === 0
              ? $t('pages.ai.tool.status.grantedZero')
              : $t('pages.ai.tool.status.grantedRoles', {
                  count: activeRoleCount(row),
                })
          }}
        </span>
        <TagOverflowGroup
          v-if="rowRoleTags(row).length > 0"
          :items="rowRoleTags(row)"
          :max="2"
        />
        <Tag v-if="invalidRoleGrants(row).length > 0" color="orange">
          {{
            $t('pages.ai.tool.table.invalidShort', {
              count: invalidRoleGrants(row).length,
            })
          }}
        </Tag>
      </div>
    </template>
    <template #action="{ row }">
      <Space v-if="hasVisibleToolActions(actionsFor(row))">
        <CardActions :items="actionsFor(row)" />
      </Space>
      <span v-else class="text-muted-foreground">
        {{ $t('pages.ai.tool.table.none') }}
      </span>
    </template>
    <template #empty>
      <div class="text-muted-foreground py-10 text-sm">
        {{ $t('pages.ai.tool.page.empty') }}
      </div>
    </template>
    <template #loading>
      <Spin :spinning="true" size="large" />
    </template>
  </VxeGrid>
</template>
