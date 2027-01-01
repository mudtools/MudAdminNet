<script setup lang="ts">
import type { SearchField, SearchFormInstance } from '@/components/table';
import type { AiWorkflowRunOpsItem } from '@mud/contracts/ai';
import type { VxeGridInstance } from 'vxe-table';

import { computed, h, ref, useTemplateRef } from 'vue';

import { aiOrchestrationRunOpsPage } from '@/api/ai/orchestration';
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

import { workflowRunColumns } from './data';
import { toRunRecordParams } from './params';
import WorkflowRunTimelineDrawer from './workflow-run-timeline-drawer.vue';

const sourceOptions = computed(() =>
  getDictOptions(DictEnum.AI_WORKFLOW_RUN_SOURCE),
);
const statusOptions = computed(() =>
  getDictOptions(DictEnum.AI_WORKFLOW_RUN_STATUS),
);

const fields = computed<SearchField[]>(() => [
  {
    allowClear: true,
    label: 'pages.ai.runRecords.filterSource',
    name: 'source',
    options: sourceOptions.value,
    type: 'select',
  },
  {
    allowClear: true,
    label: 'pages.ai.runRecords.filterStatus',
    name: 'status',
    options: statusOptions.value,
    type: 'select',
  },
  {
    label: 'pages.ai.runRecords.filterAgentId',
    name: 'agentId',
    placeholder: 'pages.ai.runRecords.filterAgentIdPlaceholder',
    type: 'input',
  },
  {
    label: 'pages.ai.runRecords.filterJobId',
    name: 'jobId',
    placeholder: 'pages.ai.runRecords.filterJobIdPlaceholder',
    type: 'input',
  },
  {
    label: 'pages.ai.runRecords.filterDate',
    name: 'runDate',
    type: 'dateRange',
  },
]);

const searchFormRef = ref<SearchFormInstance>();
const tableRef =
  useTemplateRef<VxeGridInstance<AiWorkflowRunOpsItem>>('tableRef');

const gridOptions = withDefaultVxeGridOptions<AiWorkflowRunOpsItem>({
  columns: workflowRunColumns,
  height: 'auto',
  id: 'ai-run-records-workflow',
  keepSource: true,
  pagerConfig: {},
  proxyConfig: {
    ajax: {
      query: async ({ page }, formValues) => {
        const values = await resolveQueryFormValues(searchFormRef, formValues);
        return aiOrchestrationRunOpsPage({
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

const [TimelineDrawer, timelineDrawerApi] = useVbenDrawer({
  connectedComponent: WorkflowRunTimelineDrawer,
});

function handleSubmit(values: Record<string, any>) {
  void reload(values);
}

function handleReset() {
  void reload();
}

function sourceText(source: string) {
  return dictLabel(sourceOptions.value, source);
}

function statusText(status: string) {
  return dictLabel(statusOptions.value, status);
}

function statusColor(status: string) {
  return findDictOption(statusOptions.value, status)?.listClass ?? 'default';
}

function handleTimeline(row: AiWorkflowRunOpsItem) {
  timelineDrawerApi.setData({ run: row });
  timelineDrawerApi.open();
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
          v-access:code="['ai:workflow-run:list']"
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
            {{ $t('pages.ai.runRecords.workflow.listTitle') }}
          </div>
        </template>
        <template #source="{ row }">
          {{ sourceText(row.source) }}
        </template>
        <template #status="{ row }">
          <Tag :color="statusColor(row.status)">
            {{ statusText(row.status) }}
          </Tag>
        </template>
        <template #agent="{ row }">
          {{ row.agentId }} / v{{ row.agentVersionId }}
        </template>
        <template #nodes="{ row }">
          {{ row.usedNodes }} / {{ row.budgetNodes }}
        </template>
        <template #tokens="{ row }">
          {{ row.usedTokens }} / {{ row.budgetTokens }}
        </template>
        <template #assoc="{ row }">
          {{ row.jobId ?? row.sessionId ?? '—' }}
        </template>
        <template #empty>
          <div class="text-muted-foreground py-10 text-center text-sm">
            {{ $t('pages.ai.runRecords.workflow.empty') }}
          </div>
        </template>
        <template #action="{ row }">
          <Space>
            <action-button
              v-access:code="['ai:workflow-run:list']"
              @click.stop="handleTimeline(row)"
            >
              {{ $t('pages.ai.runRecords.detail') }}
            </action-button>
          </Space>
        </template>
      </VxeGrid>
    </div>
    <TimelineDrawer />
  </div>
</template>
