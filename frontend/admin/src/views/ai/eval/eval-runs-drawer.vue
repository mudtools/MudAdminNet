<script setup lang="ts">
import type { ID } from '@/api/common';
import type { AiEvalRunView } from '@mud/contracts/ai';
import type { VxeGridInstance } from 'vxe-table';

import { computed, h, ref, useTemplateRef } from 'vue';

import { aiEvalSetRuns } from '@/api/ai/eval';
import { useVbenDrawer } from '@/components';
import {
  useTableQuery,
  withDefaultVxeGridOptions,
} from '@/components/vxe-table';
import { ReloadOutlined } from '@antdv-next/icons';
import { useI18n } from '@mud/ui/locales';
import { Button, Space, Tag } from 'antdv-next';
import { VxeGrid } from 'vxe-table';

import { runColumns } from './data';

const emit = defineEmits<{
  (e: 'showReport', run: AiEvalRunView): void;
}>();

const { t } = useI18n() as unknown as {
  t: (key: string) => string;
};

interface DrawerData {
  setId?: ID;
  setName?: string;
}

/** 状态配色：终态用色语义化，运行中保持中性 */
const STATUS_COLORS: Record<string, string> = {
  Failed: 'red',
  Running: 'processing',
  Succeeded: 'green',
};

const setTitle = computed(() => t('pages.ai.eval.runsTitle'));

function statusText(status: string) {
  const key = `pages.ai.eval.runStatus${status}`;
  const label = t(key);
  return label === key ? status : label;
}

function statusColor(status: string) {
  return STATUS_COLORS[status] ?? 'default';
}

const setId = ref<ID>();
const searchFormRef = ref();
const tableRef = useTemplateRef<VxeGridInstance<AiEvalRunView>>('tableRef');

const gridOptions = withDefaultVxeGridOptions<AiEvalRunView>({
  columns: runColumns,
  height: 'auto',
  id: 'ai-eval-runs-drawer',
  pagerConfig: {},
  proxyConfig: {
    autoLoad: false,
    showLoading: false,
    ajax: {
      query: async () => {
        if (setId.value == null) {
          return { rows: [], total: 0 };
        }
        try {
          const rows = await aiEvalSetRuns(setId.value);
          return { rows: rows ?? [], total: rows?.length ?? 0 };
        } catch (error) {
          console.error(error);
          return { rows: [], total: 0 };
        }
      },
    },
  },
  rowConfig: { keyField: 'id' },
  toolbarConfig: { slots: { buttons: 'toolbar-left' } },
});

const { reload } = useTableQuery(searchFormRef, tableRef);

const [BasicDrawer, drawerApi] = useVbenDrawer({
  async onOpenChange(isOpen) {
    if (!isOpen) {
      return null;
    }
    const data = drawerApi.getData() as DrawerData;
    setId.value = data?.setId;
    await reload();
    return null;
  },
});

function handleShowReport(row: AiEvalRunView) {
  emit('showReport', row);
}
</script>

<template>
  <BasicDrawer :title="setTitle" :width="1200">
    <VxeGrid ref="tableRef" v-bind="gridOptions" class="pt-0 pb-2">
      <template #toolbar-left>
        <Space>
          <Button :icon="h(ReloadOutlined)" @click="reload">
            {{ $t('pages.ai.eval.refresh') }}
          </Button>
        </Space>
      </template>
      <template #status="{ row }">
        <Tag :color="statusColor(row.status)">
          {{ statusText(row.status) }}
        </Tag>
      </template>
      <template #score="{ row }">
        {{ Number(row.avgScore).toFixed(3) }}
      </template>
      <template #passed="{ row }">
        {{ row.passedCases }} / {{ row.totalCases }}
      </template>
      <template #action="{ row }">
        <action-button @click.stop="handleShowReport(row)">
          {{ $t('pages.ai.eval.viewReport') }}
        </action-button>
      </template>
    </VxeGrid>
  </BasicDrawer>
</template>
