<script setup lang="ts">
import type { SearchField, SearchFormInstance } from '@/components/table';
import type { AiChatSessionOpsItem } from '@mud/contracts/ai';
import type { VxeGridInstance } from 'vxe-table';

import { h, ref, useTemplateRef } from 'vue';

import { aiChatSessionOpsPage } from '@/api/ai/agent-run';
import { useVbenDrawer } from '@/components';
import { SearchForm } from '@/components/table';
import {
  resolveQueryFormValues,
  useTableQuery,
  withDefaultVxeGridOptions,
} from '@/components/vxe-table';
import { ReloadOutlined } from '@antdv-next/icons';
import { Button, Space } from 'antdv-next';
import { VxeGrid } from 'vxe-table';

import { sessionColumns } from './data';
import { toRunRecordParams } from './params';
import SessionOpsDetailDrawer from './session-ops-detail-drawer.vue';

const fields: SearchField[] = [
  {
    label: 'pages.ai.runRecords.filterAgentId',
    name: 'agentId',
    placeholder: 'pages.ai.runRecords.filterAgentIdPlaceholder',
    type: 'input',
  },
  {
    label: 'pages.ai.runRecords.filterDate',
    name: 'runDate',
    type: 'dateRange',
  },
];

const searchFormRef = ref<SearchFormInstance>();
const tableRef =
  useTemplateRef<VxeGridInstance<AiChatSessionOpsItem>>('tableRef');

const gridOptions = withDefaultVxeGridOptions<AiChatSessionOpsItem>({
  columns: sessionColumns,
  height: 'auto',
  id: 'ai-run-records-session',
  keepSource: true,
  pagerConfig: {},
  proxyConfig: {
    ajax: {
      query: async ({ page }, formValues) => {
        const values = await resolveQueryFormValues(searchFormRef, formValues);
        return aiChatSessionOpsPage({
          pageNum: page.currentPage,
          pageSize: page.pageSize,
          ...toRunRecordParams(values),
        });
      },
    },
  },
  rowConfig: { keyField: 'sessionId' },
  toolbarConfig: { slots: { buttons: 'toolbar-left' } },
});

const { reload } = useTableQuery(searchFormRef, tableRef);

const [DetailDrawer, detailDrawerApi] = useVbenDrawer({
  connectedComponent: SessionOpsDetailDrawer,
});

function handleSubmit(values: Record<string, any>) {
  void reload(values);
}

function handleReset() {
  void reload();
}

function userLabel(row: AiChatSessionOpsItem) {
  const label = [row.userNickName, row.userName].filter(Boolean).join(' / ');
  return label || String(row.userId);
}

function agentLabel(row: AiChatSessionOpsItem) {
  if (row.agentId == null) {
    return '—';
  }
  return row.agentVersionId == null
    ? String(row.agentId)
    : `${row.agentId} / v${row.agentVersionId}`;
}

function handleDetail(row: AiChatSessionOpsItem) {
  detailDrawerApi.setData({ sessionId: row.sessionId });
  detailDrawerApi.open();
}
</script>

<template>
  <div class="flex h-full min-h-0 flex-col gap-3">
    <SearchForm
      ref="searchFormRef"
      :fields="fields"
      :keyword="{
        label: 'pages.ai.runRecords.session.filterKeyword',
        placeholder: 'pages.ai.runRecords.session.keywordPlaceholder',
      }"
      @reset="handleReset"
      @submit="handleSubmit"
    >
      <template #toolbar>
        <Button
          v-access:code="['ai:chat-session:list']"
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
            {{ $t('pages.ai.runRecords.session.listTitle') }}
          </div>
        </template>
        <template #user="{ row }">
          {{ userLabel(row) }}
        </template>
        <template #agent="{ row }">
          {{ agentLabel(row) }}
        </template>
        <template #scope="{ row }">
          {{ row.scopeKind }} / {{ row.scopeId }}
        </template>
        <template #tokens="{ row }">
          {{ row.inputTokens }} / {{ row.outputTokens }}
        </template>
        <template #empty>
          <div class="text-muted-foreground py-10 text-center text-sm">
            {{ $t('pages.ai.runRecords.session.empty') }}
          </div>
        </template>
        <template #action="{ row }">
          <Space>
            <action-button
              v-access:code="['ai:chat-session:list']"
              @click.stop="handleDetail(row)"
            >
              {{ $t('pages.ai.runRecords.detail') }}
            </action-button>
          </Space>
        </template>
      </VxeGrid>
    </div>
    <DetailDrawer />
  </div>
</template>
