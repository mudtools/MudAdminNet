<script setup lang="ts">
import type { SearchField, SearchFormInstance } from '@/components/table';
import type { AiEvalRunOpsItem } from '@mud/contracts/ai';
import type { VxeGridInstance } from 'vxe-table';

import { computed, h, ref, useTemplateRef } from 'vue';

import { aiEvalRunOpsPage } from '@/api/ai/eval';
import { useVbenDrawer } from '@/components';
import { SearchForm } from '@/components/table';
import {
  resolveQueryFormValues,
  useTableQuery,
  withDefaultVxeGridOptions,
} from '@/components/vxe-table';
import { dictLabel, findDictOption, getDictOptions } from '@/utils/dict';
import { ReloadOutlined } from '@antdv-next/icons';
import { DictEnum } from '@mud/foundation';
import { Button, Space, Tag } from 'antdv-next';
import { VxeGrid } from 'vxe-table';

import EvalReportDrawer from '../eval/eval-report-drawer.vue';
import { evalRunColumns } from './data';
import { toRunRecordParams } from './params';

const statusOptions = computed(() =>
  getDictOptions(DictEnum.AI_EVAL_RUN_STATUS),
);

const fields = computed<SearchField[]>(() => [
  {
    allowClear: true,
    label: 'pages.ai.runRecords.filterStatus',
    name: 'status',
    options: statusOptions.value,
    type: 'select',
  },
  {
    label: 'pages.ai.runRecords.filterEvalSetId',
    name: 'evalSetId',
    placeholder: 'pages.ai.runRecords.filterEvalSetIdPlaceholder',
    type: 'input',
  },
  {
    label: 'pages.ai.runRecords.filterDate',
    name: 'runDate',
    type: 'dateRange',
  },
]);

const searchFormRef = ref<SearchFormInstance>();
const tableRef = useTemplateRef<VxeGridInstance<AiEvalRunOpsItem>>('tableRef');

const gridOptions = withDefaultVxeGridOptions<AiEvalRunOpsItem>({
  columns: evalRunColumns,
  height: 'auto',
  id: 'ai-run-records-eval',
  keepSource: true,
  pagerConfig: {},
  proxyConfig: {
    ajax: {
      query: async ({ page }, formValues) => {
        const values = await resolveQueryFormValues(searchFormRef, formValues);
        return aiEvalRunOpsPage({
          pageNum: page.currentPage,
          pageSize: page.pageSize,
          ...toRunRecordParams(values),
        });
      },
    },
  },
  rowConfig: { keyField: 'runId' },
  toolbarConfig: { slots: { buttons: 'toolbar-left' } },
});

const { reload } = useTableQuery(searchFormRef, tableRef);

const [ReportDrawer, reportDrawerApi] = useVbenDrawer({
  connectedComponent: EvalReportDrawer,
});

function handleSubmit(values: Record<string, any>) {
  void reload(values);
}

function handleReset() {
  void reload();
}

function statusText(status: string) {
  return dictLabel(statusOptions.value, status);
}

function statusColor(status: string) {
  return findDictOption(statusOptions.value, status)?.listClass ?? 'default';
}

function handleReport(row: AiEvalRunOpsItem) {
  reportDrawerApi.setData({ runId: row.runId });
  reportDrawerApi.open();
}
</script>

<template>
  <div class="flex h-full min-h-0 flex-col gap-3">
    <SearchForm
      ref="searchFormRef"
      :fields="fields"
      @reset="handleReset"
      @submit="handleSubmit"
    >
      <template #toolbar>
        <Button
          v-access:code="['ai:eval:list']"
          :icon="h(ReloadOutlined)"
          @click="reload()"
        >
          {{ $t('pages.ai.runRecords.refresh') }}
        </Button>
      </template>
    </SearchForm>
    <div class="bg-card min-h-0 flex-1 overflow-hidden rounded-lg">
      <VxeGrid ref="tableRef" v-bind="gridOptions" class="pt-0 pb-2">
        <template #toolbar-left>
          <div class="text-[16px] font-medium">
            {{ $t('pages.ai.runRecords.eval.listTitle') }}
          </div>
        </template>
        <template #status="{ row }">
          <Tag :color="statusColor(row.status)">
            {{ statusText(row.status) }}
          </Tag>
        </template>
        <template #passed="{ row }">
          {{ row.passedCases }} / {{ row.totalCases }}
        </template>
        <template #score="{ row }">
          {{ Number(row.avgScore).toFixed(3) }}
        </template>
        <template #empty>
          <div class="text-muted-foreground py-10 text-center text-sm">
            {{ $t('pages.ai.runRecords.eval.empty') }}
          </div>
        </template>
        <template #action="{ row }">
          <Space>
            <action-button
              v-access:code="['ai:eval:list']"
              @click.stop="handleReport(row)"
            >
              {{ $t('pages.ai.runRecords.eval.viewReport') }}
            </action-button>
          </Space>
        </template>
      </VxeGrid>
    </div>
    <ReportDrawer />
  </div>
</template>
