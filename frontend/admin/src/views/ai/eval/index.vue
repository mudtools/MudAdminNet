<script setup lang="ts">
import type { AiAgent } from '@/api/ai/agent/model';
import type { AiEvalRunView, AiEvalSetView } from '@mud/contracts/ai';
import type { VxeGridInstance } from 'vxe-table';

import { computed, h, onMounted, ref, useTemplateRef } from 'vue';

import { aiAgentList } from '@/api/ai/agent';
import { aiEvalSets } from '@/api/ai/eval';
import { Page, useVbenDrawer, useVbenModal } from '@/components';
import {
  useTableQuery,
  withDefaultVxeGridOptions,
} from '@/components/vxe-table';
import { PlusOutlined, ReloadOutlined } from '@antdv-next/icons';
import { Button, Space, TabPane, Tabs } from 'antdv-next';
import { VxeGrid } from 'vxe-table';

import { setColumns } from './data';
import EvalBatchRunModal from './eval-batch-run-modal.vue';
import EvalCasesDrawer from './eval-cases-drawer.vue';
import EvalReportDrawer from './eval-report-drawer.vue';
import EvalRunsDrawer from './eval-runs-drawer.vue';
import EvalSetModal from './eval-set-modal.vue';
import ReplayPanel from './replay-panel.vue';

const activeTab = ref('sets');
const tableLoading = ref(false);
const searchFormRef = ref();
const setTableRef =
  useTemplateRef<VxeGridInstance<AiEvalSetView>>('setTableRef');

const agents = ref<AiAgent[]>([]);
const agentNames = computed(() => {
  const map = new Map<string, string>();
  for (const agent of agents.value) {
    map.set(String(agent.id), agent.name);
  }
  return map;
});

function agentName(agentId: number | string) {
  return agentNames.value.get(String(agentId)) ?? String(agentId);
}

const gridOptions = withDefaultVxeGridOptions<AiEvalSetView>({
  columns: setColumns,
  height: 'auto',
  id: 'ai-eval-index',
  keepSource: true,
  pagerConfig: {},
  proxyConfig: {
    showLoading: false,
    ajax: {
      query: async () => {
        tableLoading.value = true;
        try {
          const rows = await aiEvalSets();
          return { rows: rows ?? [], total: rows?.length ?? 0 };
        } catch (error) {
          console.error(error);
          return { rows: [], total: 0 };
        } finally {
          tableLoading.value = false;
        }
      },
    },
  },
  rowConfig: { keyField: 'id' },
  toolbarConfig: { slots: { buttons: 'toolbar-left' } },
});

const { reload: reloadSets } = useTableQuery(searchFormRef, setTableRef);

const [EvalSetModalComponent, evalSetModalApi] = useVbenModal({
  connectedComponent: EvalSetModal,
});

const [EvalBatchRunModalComponent, batchRunModalApi] = useVbenModal({
  connectedComponent: EvalBatchRunModal,
});

const [EvalCasesDrawerComponent, casesDrawerApi] = useVbenDrawer({
  connectedComponent: EvalCasesDrawer,
});

const [EvalReportDrawerComponent, reportDrawerApi] = useVbenDrawer({
  connectedComponent: EvalReportDrawer,
});

const [EvalRunsDrawerComponent, runsDrawerApi] = useVbenDrawer({
  connectedComponent: EvalRunsDrawer,
});

function handleCreateSet() {
  evalSetModalApi.open();
}

function handleViewCases(row: AiEvalSetView) {
  casesDrawerApi.setData({ setId: row.id });
  casesDrawerApi.open();
}

function handleViewRuns(row: AiEvalSetView) {
  runsDrawerApi.setData({ setId: row.id, setName: row.name });
  runsDrawerApi.open();
}

function handleBatchRun(row: AiEvalSetView) {
  batchRunModalApi.setData({
    casesCount: row.casesCount,
    setId: row.id,
    setName: row.name,
  });
  batchRunModalApi.open();
}

function handleReportCreated(run: AiEvalRunView) {
  reportDrawerApi.setData({ run });
  reportDrawerApi.open();
}

onMounted(async () => {
  try {
    const result = await aiAgentList({ pageNum: 1, pageSize: 200 });
    agents.value = result?.rows ?? [];
  } catch (error) {
    console.error(error);
  }
});
</script>

<template>
  <Page :auto-content-height="true">
    <div
      class="bg-card flex h-full min-h-0 flex-col overflow-hidden rounded-lg p-4"
    >
      <Tabs
        v-model:active-key="activeTab"
        class="h-full min-h-0"
        :classes="{
          body: 'h-full min-h-0',
          content: 'h-full min-h-0',
        }"
      >
        <TabPane key="sets" :tab="$t('pages.ai.eval.tabSets')">
          <div class="flex h-full min-h-0 flex-col overflow-hidden">
            <VxeGrid ref="setTableRef" v-bind="gridOptions" class="pt-0 pb-2">
              <template #toolbar-left>
                <Space>
                  <span class="text-[16px] font-medium">
                    {{ $t('pages.ai.eval.listTitle') }}
                  </span>
                  <Button
                    v-access:code="['ai:eval:list']"
                    :icon="h(ReloadOutlined)"
                    size="small"
                    @click="reloadSets"
                  >
                    {{ $t('pages.ai.eval.refresh') }}
                  </Button>
                  <Button
                    v-access:code="['ai:eval:manage']"
                    :icon="h(PlusOutlined)"
                    size="small"
                    type="primary"
                    @click="handleCreateSet"
                  >
                    {{ $t('pages.ai.eval.createSet') }}
                  </Button>
                </Space>
              </template>
              <template #agent="{ row }">
                {{ agentName(row.agentId) }}
              </template>
              <template #action="{ row }">
                <Space>
                  <action-button
                    v-access:code="['ai:eval:list']"
                    @click.stop="handleViewCases(row)"
                  >
                    {{ $t('pages.ai.eval.viewCases') }}
                  </action-button>
                  <action-button
                    v-access:code="['ai:eval:list']"
                    @click.stop="handleViewRuns(row)"
                  >
                    {{ $t('pages.ai.eval.viewRuns') }}
                  </action-button>
                  <action-button
                    v-access:code="['ai:eval:manage']"
                    @click.stop="handleBatchRun(row)"
                  >
                    {{ $t('pages.ai.eval.batchRun') }}
                  </action-button>
                </Space>
              </template>
            </VxeGrid>
          </div>
        </TabPane>
        <TabPane key="replay" :tab="$t('pages.ai.eval.tabReplay')">
          <div class="h-full overflow-auto">
            <ReplayPanel />
          </div>
        </TabPane>
      </Tabs>
    </div>
    <EvalSetModalComponent @created="reloadSets" />
    <EvalBatchRunModalComponent @created="handleReportCreated" />
    <EvalCasesDrawerComponent />
    <EvalRunsDrawerComponent @show-report="handleReportCreated" />
    <EvalReportDrawerComponent />
  </Page>
</template>

<style scoped>
/* 本页表格需占满标签内容区，覆盖全局 .vxe-grid 的 auto 高度 */
:deep(.vxe-grid) {
  height: 100% !important;
}
</style>
