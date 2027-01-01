<script setup lang="ts">
import type { AiAutoTask } from '@mud/contracts/ai';
import type { VxeGridInstance, VxeGridListeners } from 'vxe-table';

import { computed, h, ref, useTemplateRef } from 'vue';
import { useRouter } from 'vue-router';

import {
  aiAutoTaskList,
  aiAutoTaskPause,
  aiAutoTaskRemove,
  aiAutoTaskResume,
  aiAutoTaskTrigger,
} from '@/api/ai/auto-task';
import { Page, useVbenModal } from '@/components';
import {
  resolveQueryFormValues,
  useTableQuery,
  withDefaultVxeGridOptions,
} from '@/components/vxe-table';
import { dictLabel, findDictOption, getDictOptions } from '@/utils/dict';
import { PlusOutlined, ReloadOutlined } from '@antdv-next/icons';
import { DictEnum, formatDateTime } from '@mud/foundation';
import { CardViewPanel } from '@mud/ui/business/card-view-panel';
import { ViewModeSwitch } from '@mud/ui/business/view-mode-switch';
import { useDualViewList } from '@mud/ui/grid/use-dual-view-list';
import { useI18n } from '@mud/ui/locales';
import { Button, message, Space, Spin, Tag } from 'antdv-next';
import { VxeGrid } from 'vxe-table';

import {
  AUTO_TASK_PAGE_SIZE,
  autoTaskLastRunExcerpt,
  autoTaskStatusColor,
  autoTaskStatusLabel,
  canTriggerAutoTask,
  deriveAutoTaskStatus,
  filterAutoTasks,
  formatSchedule,
  AUTO_TASK_MESSAGE_NS as NS,
} from './auto-task';
import AutoTaskCard from './auto-task-card.vue';
import { autoTaskErrorMessage, mapAutoTaskError } from './auto-task-errors';
import AutoTaskFormModal from './auto-task-form-modal.vue';
import AutoTaskSearchForm from './auto-task-search.vue';
import { autoTaskColumns } from './data';

const router = useRouter();

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, number | string>) => string;
};

const tasks = ref<AiAutoTask[]>([]);
const tableLoading = ref(false);
const searchFormRef = ref<InstanceType<typeof AutoTaskSearchForm>>();
const tableRef = useTemplateRef<VxeGridInstance<AiAutoTask>>('tableRef');

const [AutoTaskModal, autoTaskModalApi] = useVbenModal({
  connectedComponent: AutoTaskFormModal,
});

const runStatusOptions = computed(() =>
  getDictOptions(DictEnum.AI_AGENT_RUN_STATUS),
);

/** 智能体筛选项从任务清单派生，已删除智能体给出占位文案 */
const agentFilterChoices = computed(() => {
  const map = new Map<string, string>();
  for (const task of tasks.value) {
    if (task.agentId && !map.has(task.agentId)) {
      map.set(task.agentId, task.agentName || t(`${NS}.agentDeleted`));
    }
  }
  return Array.from(map, ([value, label]) => ({ label, value }));
});

function showError(caught: unknown, fallback: string) {
  const text = autoTaskErrorMessage(caught, fallback);
  const mapping = mapAutoTaskError(text);
  message.error(mapping.messageKey ? t(mapping.messageKey) : text);
}

/** 任务清单接口一次性返回全量数据，筛选与分页均在客户端完成 */
async function fetchTasks(values: Record<string, any>) {
  const rows = (await aiAutoTaskList()) ?? [];
  tasks.value = rows;
  return filterAutoTasks(rows, values);
}

const gridOptions = withDefaultVxeGridOptions<AiAutoTask>({
  columns: autoTaskColumns,
  height: 'auto',
  keepSource: true,
  pagerConfig: {},
  proxyConfig: {
    showLoading: false,
    ajax: {
      query: async ({ page }, formValues) => {
        const values = await resolveQueryFormValues(searchFormRef, formValues);
        tableLoading.value = true;
        try {
          const rows = await fetchTasks(values);
          const start = (page.currentPage - 1) * page.pageSize;
          return {
            rows: rows.slice(start, start + page.pageSize),
            total: rows.length,
          };
        } catch (caught) {
          showError(caught, t(`${NS}.loadFailed`));
          return { rows: [], total: 0 };
        } finally {
          tableLoading.value = false;
        }
      },
    },
  },
  rowConfig: { keyField: 'jobId' },
  toolbarConfig: { slots: { buttons: 'toolbar-left' } },
  id: 'ai-auto-task-list',
});

const gridEvents: VxeGridListeners = {};

const { query, reload } = useTableQuery(searchFormRef, tableRef);

/** 表格与卡片共用同一份筛选条件；表格侧交给 vxe 代理查询 */
const {
  viewMode,
  cardRows,
  cardLoading,
  cardPage,
  totalPages,
  refresh,
  handleSearchSubmit,
  handleSearchReset,
  previousPage,
  nextPage,
} = useDualViewList<AiAutoTask>({
  pageSize: AUTO_TASK_PAGE_SIZE,
  buildQuery: (values, page) => ({
    agentId: values.agentId || undefined,
    keyword: String(values.keyword ?? '').trim(),
    pageNum: page.pageNum,
    pageSize: page.pageSize,
    status: values.status || undefined,
  }),
  fetch: async (params) => {
    const rows = await fetchTasks(params);
    const start = (params.pageNum - 1) * params.pageSize;
    return {
      rows: rows.slice(start, start + params.pageSize),
      total: rows.length,
    };
  },
  onError: (caught) => showError(caught, t(`${NS}.loadFailed`)),
  table: {
    refresh: () => query(),
    search: (values) => reload(values),
  },
});

function openCreate() {
  autoTaskModalApi.setData({ record: null });
  autoTaskModalApi.open();
}

function openEdit(record: AiAutoTask) {
  autoTaskModalApi.setData({ record });
  autoTaskModalApi.open();
}

function handleReload() {
  void refresh();
}

function runStatusText(status: string) {
  return dictLabel(runStatusOptions.value, status);
}

function runStatusColor(status: string) {
  return findDictOption(runStatusOptions.value, status)?.listClass ?? 'default';
}

function lastRunExcerpt(record: AiAutoTask) {
  return autoTaskLastRunExcerpt(record);
}

function canTrigger(record: AiAutoTask) {
  return canTriggerAutoTask(record);
}

async function handleToggle(record: AiAutoTask) {
  try {
    if (record.paused) {
      await aiAutoTaskResume(record.jobId);
    } else {
      await aiAutoTaskPause(record.jobId);
    }
    await refresh();
  } catch (caught) {
    showError(caught, t(`${NS}.loadFailed`));
  }
}

async function handleTrigger(record: AiAutoTask) {
  try {
    await aiAutoTaskTrigger(record.jobId);
    await refresh();
  } catch (caught) {
    showError(caught, t(`${NS}.loadFailed`));
  }
}

/** 下钻运行记录页：任务筛选走路由 query，刷新与分享可复现 */
function handleViewRuns(record: AiAutoTask) {
  void router.push({
    path: '/ai-ops/run-records',
    query: { jobId: record.jobId, jobName: record.jobName },
  });
}

function handleDelete(record: AiAutoTask) {
  window.modal.confirm({
    content: t(`${NS}.deleteConfirm`, { name: record.jobName }),
    onOk: async () => {
      try {
        await aiAutoTaskRemove(record.jobId);
        await refresh();
      } catch (caught) {
        showError(caught, t(`${NS}.loadFailed`));
      }
    },
    title: t('pages.common.tip'),
  });
}
</script>

<template>
  <Page :auto-content-height="true">
    <div class="flex h-full min-h-0 flex-col gap-3">
      <Spin
        :delay="300"
        size="large"
        :spinning="tableLoading"
        :styles="{ root: { height: '100%' }, container: { height: '100%' } }"
      >
        <div class="flex h-full min-h-0 flex-col gap-3">
          <AutoTaskSearchForm
            ref="searchFormRef"
            :agent-options="agentFilterChoices"
            @reset="handleSearchReset"
            @submit="handleSearchSubmit"
          >
            <template #toolbar>
              <div class="flex min-w-0 flex-wrap items-center gap-2">
                <ViewModeSwitch v-model="viewMode" />
                <span class="bg-border mx-1 h-5 w-px shrink-0" />
                <Button :icon="h(ReloadOutlined)" @click="refresh">
                  {{ $t('pages.common.refresh') }}
                </Button>
                <Button
                  v-access:code="['ai:auto-task:manage']"
                  :icon="h(PlusOutlined)"
                  type="primary"
                  @click="openCreate"
                >
                  {{ $t('pages.ai.agentRun.autoTask.create') }}
                </Button>
              </div>
            </template>
          </AutoTaskSearchForm>

          <div class="bg-card min-h-0 flex-1 overflow-hidden rounded-lg">
            <VxeGrid
              v-if="viewMode === 'table'"
              ref="tableRef"
              v-on="gridEvents"
              v-bind="gridOptions"
              class="pt-0 pb-2"
            >
              <template #toolbar-left>
                <div class="text-[16px] font-medium">
                  {{ $t('pages.ai.agentRun.autoTask.listTitle') }}
                </div>
              </template>
              <template #name="{ row }">
                <div class="font-medium">{{ row.jobName }}</div>
                <div
                  v-if="row.description"
                  class="text-muted-foreground text-xs"
                >
                  {{ row.description }}
                </div>
              </template>
              <template #agent="{ row }">
                <div class="flex items-center gap-1">
                  <span>{{
                    row.agentName ||
                    $t('pages.ai.agentRun.autoTask.agentDeleted')
                  }}</span>
                  <Tag v-if="!row.agentAvailable" color="warning">
                    {{ $t('pages.ai.agentRun.autoTask.agentUnavailable') }}
                  </Tag>
                </div>
              </template>
              <template #schedule="{ row }">
                {{ formatSchedule(row.schedule, t) }}
              </template>
              <template #status="{ row }">
                <Tag :color="autoTaskStatusColor(deriveAutoTaskStatus(row))">
                  {{ autoTaskStatusLabel(deriveAutoTaskStatus(row), t) }}
                </Tag>
              </template>
              <template #nextFireTime="{ row }">
                <span v-if="row.nextFireTime">
                  {{ formatDateTime(row.nextFireTime) || row.nextFireTime }}
                </span>
                <span v-else class="text-muted-foreground">
                  {{ $t('pages.ai.agentRun.autoTask.nextFireTimeEmpty') }}
                </span>
              </template>
              <template #lastRun="{ row }">
                <template v-if="row.lastRun">
                  <div class="flex items-center gap-1">
                    <Tag :color="runStatusColor(row.lastRun.status)">
                      {{ runStatusText(row.lastRun.status) }}
                    </Tag>
                    <span class="text-muted-foreground text-xs">
                      {{
                        formatDateTime(
                          row.lastRun.finishedAt ?? row.lastRun.createTime,
                        ) || ''
                      }}
                    </span>
                  </div>
                  <div
                    v-if="lastRunExcerpt(row)"
                    class="text-muted-foreground max-w-[220px] truncate text-xs"
                    :title="lastRunExcerpt(row)"
                  >
                    {{ lastRunExcerpt(row) }}
                  </div>
                </template>
                <span v-else class="text-muted-foreground">
                  {{ $t('pages.ai.agentRun.autoTask.lastRunEmpty') }}
                </span>
              </template>
              <template #action="{ row }">
                <Space :size="0">
                  <action-button
                    v-access:code="['ai:auto-task:manage']"
                    @click="openEdit(row)"
                  >
                    {{ $t('pages.ai.agentRun.autoTask.actionEdit') }}
                  </action-button>
                  <action-button
                    v-if="row.triggerType !== 'manual'"
                    v-access:code="['ai:auto-task:manage']"
                    @click="handleToggle(row)"
                  >
                    {{
                      row.paused
                        ? $t('pages.ai.agentRun.autoTask.actionResume')
                        : $t('pages.ai.agentRun.autoTask.actionPause')
                    }}
                  </action-button>
                  <action-button
                    v-if="canTrigger(row)"
                    v-access:code="['ai:auto-task:manage']"
                    @click="handleTrigger(row)"
                  >
                    {{ $t('pages.ai.agentRun.autoTask.actionTrigger') }}
                  </action-button>
                  <action-button
                    v-access:code="['ai:agent-run:list']"
                    @click="handleViewRuns(row)"
                  >
                    {{ $t('pages.ai.agentRun.autoTask.actionViewRuns') }}
                  </action-button>
                  <action-button
                    v-access:code="['ai:auto-task:manage']"
                    danger
                    @click="handleDelete(row)"
                  >
                    {{ $t('pages.ai.agentRun.autoTask.actionDelete') }}
                  </action-button>
                </Space>
              </template>
              <template #empty>
                <div class="flex flex-col items-center gap-2 py-10">
                  <template v-if="tasks.length === 0">
                    <div class="text-base font-medium">
                      {{ $t('pages.ai.agentRun.autoTask.emptyTitle') }}
                    </div>
                    <div
                      class="text-muted-foreground max-w-md text-center text-sm"
                    >
                      {{ $t('pages.ai.agentRun.autoTask.emptyDesc') }}
                    </div>
                    <Button
                      v-access:code="['ai:auto-task:manage']"
                      type="primary"
                      @click="openCreate"
                    >
                      + {{ $t('pages.ai.agentRun.autoTask.emptyAction') }}
                    </Button>
                  </template>
                  <div v-else class="text-muted-foreground text-sm">
                    {{ $t('pages.ai.agentRun.autoTask.emptyFiltered') }}
                  </div>
                </div>
              </template>
              <template #loading>
                <Spin :spinning="true" size="large" />
              </template>
            </VxeGrid>

            <CardViewPanel
              v-else
              :empty-text="$t('pages.ai.agentRun.autoTask.emptyFiltered')"
              :loading="cardLoading"
              :page-num="cardPage.pageNum"
              row-key="jobId"
              :rows="cardRows"
              :total-pages="totalPages"
              @next="nextPage"
              @prev="previousPage"
            >
              <template #default="{ record }">
                <AutoTaskCard
                  :record="record"
                  @delete="handleDelete"
                  @edit="openEdit"
                  @toggle="handleToggle"
                  @trigger="handleTrigger"
                  @view-runs="handleViewRuns"
                />
              </template>
              <template #empty>
                <div class="flex flex-col items-center gap-2 py-10">
                  <template v-if="tasks.length === 0">
                    <div class="text-base font-medium">
                      {{ $t('pages.ai.agentRun.autoTask.emptyTitle') }}
                    </div>
                    <div
                      class="text-muted-foreground max-w-md text-center text-sm"
                    >
                      {{ $t('pages.ai.agentRun.autoTask.emptyDesc') }}
                    </div>
                    <Button
                      v-access:code="['ai:auto-task:manage']"
                      type="primary"
                      @click="openCreate"
                    >
                      + {{ $t('pages.ai.agentRun.autoTask.emptyAction') }}
                    </Button>
                  </template>
                  <div v-else class="text-muted-foreground text-sm">
                    {{ $t('pages.ai.agentRun.autoTask.emptyFiltered') }}
                  </div>
                </div>
              </template>
            </CardViewPanel>
          </div>
        </div>
      </Spin>

      <AutoTaskModal @reload="handleReload" />
    </div>
  </Page>
</template>
