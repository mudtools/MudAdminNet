<script setup lang="ts">
import type { AiAutoTask } from '@mud/contracts/ai';

import type { AutoTaskStatusKey } from './auto-task';

import { computed, h, onMounted, ref, watch } from 'vue';

import {
  aiAutoTaskList,
  aiAutoTaskPause,
  aiAutoTaskRemove,
  aiAutoTaskResume,
  aiAutoTaskTrigger,
} from '@/api/ai/auto-task';
import { useVbenModal } from '@/components';
import { dictLabel, findDictOption, getDictOptions } from '@/utils/dict';
import { ReloadOutlined } from '@antdv-next/icons';
import { DictEnum, formatDateTime } from '@mud/foundation';
import { useI18n } from '@mud/ui/locales';
import { Button, Input, message, Select, Space, Table, Tag } from 'antdv-next';

import {
  AUTO_TASK_PAGE_SIZE,
  autoTaskStatusColor,
  autoTaskStatusLabel,
  deriveAutoTaskStatus,
  formatSchedule,
  AUTO_TASK_MESSAGE_NS as NS,
} from './auto-task';
import { autoTaskErrorMessage, mapAutoTaskError } from './auto-task-errors';
import AutoTaskFormModal from './auto-task-form-modal.vue';

const emit = defineEmits<{
  viewRuns: [payload: { jobId: string; jobName: string }];
}>();

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, number | string>) => string;
};

const tasks = ref<AiAutoTask[]>([]);
const loading = ref(false);
const keyword = ref('');
const agentFilter = ref<string | undefined>();
const statusFilter = ref<AutoTaskStatusKey | undefined>();
const currentPage = ref(1);

const [AutoTaskModal, autoTaskModalApi] = useVbenModal({
  connectedComponent: AutoTaskFormModal,
});

const runStatusOptions = computed(() =>
  getDictOptions(DictEnum.AI_AGENT_RUN_STATUS),
);

const statusChoices = computed(() =>
  (['enabled', 'paused', 'manual', 'pending', 'executorMissing'] as const).map(
    (status) => ({
      label: autoTaskStatusLabel(status, t),
      value: status,
    }),
  ),
);

const agentFilterChoices = computed(() => {
  const map = new Map<string, string>();
  for (const task of tasks.value) {
    if (task.agentId && !map.has(task.agentId)) {
      map.set(task.agentId, task.agentName || t(`${NS}.agentDeleted`));
    }
  }
  return Array.from(map, ([value, label]) => ({ label, value }));
});

const filteredTasks = computed(() => {
  const kw = keyword.value.trim().toLowerCase();
  return tasks.value.filter((task) => {
    if (kw && !task.jobName.toLowerCase().includes(kw)) {
      return false;
    }
    if (agentFilter.value && task.agentId !== agentFilter.value) {
      return false;
    }
    if (
      statusFilter.value &&
      deriveAutoTaskStatus(task) !== statusFilter.value
    ) {
      return false;
    }
    return true;
  });
});

const pagedTasks = computed(() => {
  const start = (currentPage.value - 1) * AUTO_TASK_PAGE_SIZE;
  return filteredTasks.value.slice(start, start + AUTO_TASK_PAGE_SIZE);
});

const pagination = computed(() => ({
  current: currentPage.value,
  hideOnSinglePage: true,
  pageSize: AUTO_TASK_PAGE_SIZE,
  showSizeChanger: false,
  total: filteredTasks.value.length,
}));

const columns = computed(() => [
  { dataIndex: 'jobName', key: 'name', title: t(`${NS}.columnName`) },
  { key: 'agent', title: t(`${NS}.columnAgent`), width: 170 },
  { key: 'schedule', title: t(`${NS}.columnSchedule`), width: 170 },
  { key: 'status', title: t(`${NS}.columnStatus`), width: 130 },
  { key: 'nextFireTime', title: t(`${NS}.columnNextFireTime`), width: 170 },
  { key: 'lastRun', title: t(`${NS}.columnLastRun`), width: 230 },
  {
    key: 'action',
    title: t(`${NS}.columnActions`),
    width: 320,
  },
]);

watch([keyword, agentFilter, statusFilter], () => {
  currentPage.value = 1;
});

function showError(caught: unknown, fallback: string) {
  const text = autoTaskErrorMessage(caught, fallback);
  const mapping = mapAutoTaskError(text);
  message.error(mapping.messageKey ? t(mapping.messageKey) : text);
}

async function loadTasks() {
  loading.value = true;
  try {
    tasks.value = (await aiAutoTaskList()) ?? [];
    const maxPage = Math.max(
      1,
      Math.ceil(filteredTasks.value.length / AUTO_TASK_PAGE_SIZE),
    );
    if (currentPage.value > maxPage) {
      currentPage.value = maxPage;
    }
  } catch (caught) {
    showError(caught, t(`${NS}.loadFailed`));
  } finally {
    loading.value = false;
  }
}

function refresh() {
  void loadTasks();
}

function handleTableChange(pager: { current?: number }) {
  currentPage.value = pager.current ?? 1;
}

function openCreate() {
  autoTaskModalApi.setData({ record: null });
  autoTaskModalApi.open();
}

function openEdit(record: AiAutoTask) {
  autoTaskModalApi.setData({ record });
  autoTaskModalApi.open();
}

function handleReload() {
  void loadTasks();
}

function runStatusText(status: string) {
  return dictLabel(runStatusOptions.value, status);
}

function runStatusColor(status: string) {
  return findDictOption(runStatusOptions.value, status)?.listClass ?? 'default';
}

function lastRunExcerpt(record: AiAutoTask) {
  return record.lastRun?.resultSummary || record.lastRun?.errorCode || '';
}

function canTrigger(record: AiAutoTask) {
  return (
    record.syncState === 'synced' &&
    (record.triggerType === 'manual' || !record.paused)
  );
}

async function handleToggle(record: AiAutoTask) {
  try {
    if (record.paused) {
      await aiAutoTaskResume(record.jobId);
    } else {
      await aiAutoTaskPause(record.jobId);
    }
    await loadTasks();
  } catch (caught) {
    showError(caught, t(`${NS}.loadFailed`));
  }
}

async function handleTrigger(record: AiAutoTask) {
  try {
    await aiAutoTaskTrigger(record.jobId);
    await loadTasks();
  } catch (caught) {
    showError(caught, t(`${NS}.loadFailed`));
  }
}

function handleViewRuns(record: AiAutoTask) {
  emit('viewRuns', { jobId: record.jobId, jobName: record.jobName });
}

function handleDelete(record: AiAutoTask) {
  window.modal.confirm({
    content: t(`${NS}.deleteConfirm`, { name: record.jobName }),
    onOk: async () => {
      try {
        await aiAutoTaskRemove(record.jobId);
        await loadTasks();
      } catch (caught) {
        showError(caught, t(`${NS}.loadFailed`));
      }
    },
    title: t('pages.common.tip'),
  });
}

onMounted(() => {
  void loadTasks();
});
</script>

<template>
  <div class="flex h-full min-h-0 flex-col gap-3">
    <div class="flex flex-wrap items-center gap-2">
      <Input
        v-model:value="keyword"
        allow-clear
        class="w-56"
        :placeholder="$t('pages.ai.agentRun.autoTask.searchPlaceholder')"
      />
      <Select
        v-model:value="agentFilter"
        allow-clear
        class="w-48"
        :options="agentFilterChoices"
        :placeholder="$t('pages.ai.agentRun.autoTask.filterAgentAll')"
      />
      <Select
        v-model:value="statusFilter"
        allow-clear
        class="w-40"
        :options="statusChoices"
        :placeholder="$t('pages.ai.agentRun.autoTask.filterStatusAll')"
      />
      <Button :icon="h(ReloadOutlined)" @click="refresh">
        {{ $t('pages.common.refresh') }}
      </Button>
      <div class="flex-1"></div>
      <Button
        v-access:code="['ai:auto-task:manage']"
        type="primary"
        @click="openCreate"
      >
        + {{ $t('pages.ai.agentRun.autoTask.create') }}
      </Button>
    </div>

    <div class="bg-card min-h-0 flex-1 overflow-auto rounded-lg">
      <Table
        :columns="columns"
        :data-source="pagedTasks"
        :loading="loading"
        :pagination="pagination"
        row-key="jobId"
        @change="handleTableChange"
      >
        <template #bodyCell="{ column, record }">
          <template v-if="column.key === 'name'">
            <div class="font-medium">{{ record.jobName }}</div>
            <div
              v-if="record.description"
              class="text-muted-foreground text-xs"
            >
              {{ record.description }}
            </div>
          </template>
          <template v-else-if="column.key === 'agent'">
            <div class="flex items-center gap-1">
              <span>{{
                record.agentName ||
                $t('pages.ai.agentRun.autoTask.agentDeleted')
              }}</span>
              <Tag v-if="!record.agentAvailable" color="warning">
                {{ $t('pages.ai.agentRun.autoTask.agentUnavailable') }}
              </Tag>
            </div>
          </template>
          <template v-else-if="column.key === 'schedule'">
            {{ formatSchedule(record.schedule, t) }}
          </template>
          <template v-else-if="column.key === 'status'">
            <Tag :color="autoTaskStatusColor(deriveAutoTaskStatus(record))">
              {{ autoTaskStatusLabel(deriveAutoTaskStatus(record), t) }}
            </Tag>
          </template>
          <template v-else-if="column.key === 'nextFireTime'">
            <span v-if="record.nextFireTime">
              {{ formatDateTime(record.nextFireTime) || record.nextFireTime }}
            </span>
            <span v-else class="text-muted-foreground">
              {{ $t('pages.ai.agentRun.autoTask.nextFireTimeEmpty') }}
            </span>
          </template>
          <template v-else-if="column.key === 'lastRun'">
            <template v-if="record.lastRun">
              <div class="flex items-center gap-1">
                <Tag :color="runStatusColor(record.lastRun.status)">
                  {{ runStatusText(record.lastRun.status) }}
                </Tag>
                <span class="text-muted-foreground text-xs">
                  {{
                    formatDateTime(
                      record.lastRun.finishedAt ?? record.lastRun.createTime,
                    ) || ''
                  }}
                </span>
              </div>
              <div
                v-if="lastRunExcerpt(record)"
                class="text-muted-foreground max-w-[220px] truncate text-xs"
                :title="lastRunExcerpt(record)"
              >
                {{ lastRunExcerpt(record) }}
              </div>
            </template>
            <span v-else class="text-muted-foreground">
              {{ $t('pages.ai.agentRun.autoTask.lastRunEmpty') }}
            </span>
          </template>
          <template v-else-if="column.key === 'action'">
            <Space :size="0">
              <Button
                v-access:code="['ai:auto-task:manage']"
                size="small"
                type="link"
                @click="openEdit(record)"
              >
                {{ $t('pages.ai.agentRun.autoTask.actionEdit') }}
              </Button>
              <Button
                v-if="record.triggerType !== 'manual'"
                v-access:code="['ai:auto-task:manage']"
                size="small"
                type="link"
                @click="handleToggle(record)"
              >
                {{
                  record.paused
                    ? $t('pages.ai.agentRun.autoTask.actionResume')
                    : $t('pages.ai.agentRun.autoTask.actionPause')
                }}
              </Button>
              <Button
                v-if="canTrigger(record)"
                v-access:code="['ai:auto-task:manage']"
                size="small"
                type="link"
                @click="handleTrigger(record)"
              >
                {{ $t('pages.ai.agentRun.autoTask.actionTrigger') }}
              </Button>
              <Button
                v-access:code="['ai:agent-run:list']"
                size="small"
                type="link"
                @click="handleViewRuns(record)"
              >
                {{ $t('pages.ai.agentRun.autoTask.actionViewRuns') }}
              </Button>
              <Button
                v-access:code="['ai:auto-task:manage']"
                danger
                size="small"
                type="link"
                @click="handleDelete(record)"
              >
                {{ $t('pages.ai.agentRun.autoTask.actionDelete') }}
              </Button>
            </Space>
          </template>
        </template>

        <template #emptyText>
          <div v-if="!loading" class="flex flex-col items-center gap-2 py-10">
            <template v-if="tasks.length === 0">
              <div class="text-base font-medium">
                {{ $t('pages.ai.agentRun.autoTask.emptyTitle') }}
              </div>
              <div class="text-muted-foreground max-w-md text-center text-sm">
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
      </Table>
    </div>

    <AutoTaskModal @reload="handleReload" />
  </div>
</template>
