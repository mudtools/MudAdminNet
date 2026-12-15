<script setup lang="ts">
import type { JobInfo } from '@/api/monitor/job/model';
import type {
  VxeGridInstance,
  VxeGridListeners,
  VxeGridProps,
} from 'vxe-table';

import { computed, h, ref, useTemplateRef } from 'vue';
import { useRouter } from 'vue-router';

import {
  deleteCustomJob,
  jobExport,
  jobList,
  pauseCustomJob,
  pauseJob,
  pauseJobs,
  resumeCustomJob,
  resumeJob,
  resumeJobs,
} from '@/api/monitor/job';
import { ExportButton, useVbenDrawer, useVbenModal } from '@/components';
import { FormSelect } from '@/components/global/form';
import { withDefaultVxeGridOptions } from '@/components/vxe-table';
import {
  PauseCircleOutlined,
  PlayCircleOutlined,
  PlusOutlined,
  ReloadOutlined,
  RobotOutlined,
} from '@antdv-next/icons';
import { useI18n } from '@mud/ui/locales';
import { Alert, Button, Popconfirm, Tag, Tooltip } from 'antdv-next';
import dayjs from 'dayjs';
import { VxeGrid } from 'vxe-table';

import { aiChatRoute, buildJobAskPrompt } from '../ask-ai';
import { errorMessage } from '../shared';
import JobDetailDrawer from './job-detail-drawer.vue';
import JobFormModal from './job-form-modal.vue';
import TriggerJobModal from './trigger-job-modal.vue';

const emit = defineEmits<{
  /** 查看某任务的执行历史 */
  filterJob: [jobName: string];
}>();

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, number | string>) => string;
};
const router = useRouter();

const triggerTypeLabel: Record<JobInfo['triggerType'], string> = {
  cron: 'pages.monitor.scheduler.enum.cron',
  interval: 'pages.monitor.scheduler.enum.interval',
  manual: 'pages.monitor.scheduler.enum.manualOnly',
};

const syncStateLabel: Record<string, string> = {
  executorMissing: 'pages.monitor.scheduler.enum.syncExecutorMissing',
  pending: 'pages.monitor.scheduler.enum.syncPending',
  synced: 'pages.monitor.scheduler.enum.syncSynced',
};

const columns: VxeGridProps['columns'] = [
  {
    type: 'seq',
    title: 'pages.common.serial',
    width: 60,
    align: 'center',
  },
  {
    field: 'name',
    title: 'pages.monitor.scheduler.job.name',
    minWidth: 180,
    formatter: ({ row }) => displayNameOf(row),
  },
  { field: 'group', title: 'pages.monitor.scheduler.job.group', width: 110 },
  {
    field: 'source',
    title: 'pages.monitor.scheduler.job.source',
    width: 170,
    slots: { default: 'source' },
  },
  {
    field: 'description',
    title: 'pages.monitor.scheduler.job.description',
    minWidth: 180,
  },
  {
    field: 'jobParams',
    title: 'pages.monitor.scheduler.job.jobParams',
    minWidth: 160,
    showOverflow: 'tooltip',
    formatter: ({ cellValue }) => cellValue || '-',
  },
  {
    field: 'triggerType',
    title: 'pages.monitor.scheduler.job.triggerType',
    width: 100,
    slots: { default: 'triggerType' },
  },
  {
    field: 'plan',
    title: 'pages.monitor.scheduler.job.plan',
    minWidth: 150,
    slots: { default: 'plan' },
  },
  {
    field: 'nextFireTime',
    title: 'pages.monitor.scheduler.job.nextFireTime',
    width: 160,
    slots: { default: 'nextFireTime' },
  },
  {
    field: 'paused',
    title: 'pages.common.status',
    width: 100,
    slots: { default: 'status' },
  },
  {
    field: 'retry',
    title: 'pages.monitor.scheduler.job.retry',
    width: 120,
    slots: { default: 'retry' },
  },
  {
    field: 'action',
    fixed: 'right',
    slots: { default: 'action' },
    title: 'pages.common.action',
    resizable: false,
    width: 'auto',
  },
];

const gridOptions = withDefaultVxeGridOptions<JobInfo>({
  columns,
  height: 'auto',
  keepSource: true,
  pagerConfig: {},
  proxyConfig: {
    showLoading: false,
    ajax: {
      // 后端返回全量执行器清单（不分页），翻页由前端切片实现
      query: async ({ page }) => {
        const rows = await jobList();
        const groups = [...new Set(rows.map((row) => row.group))].sort();
        groupOptions.value = groups.map((group) => ({
          label: group,
          value: group,
        }));
        if (!selectedGroup.value || !groups.includes(selectedGroup.value)) {
          selectedGroup.value = groups[0];
        }
        manageable.value =
          rows.length === 0 ? true : (rows[0]?.manageable ?? true);
        const start = (page.currentPage - 1) * page.pageSize;
        return {
          rows: rows.slice(start, start + page.pageSize),
          total: rows.length,
        };
      },
    },
  },
  rowConfig: { keyField: 'name' },
  toolbarConfig: {
    slots: { buttons: 'toolbar-left', tools: 'toolbar-right' },
  },
  id: 'monitor-scheduler-jobs',
});

const gridEvents: VxeGridListeners = {};
const tableRef = useTemplateRef<VxeGridInstance<JobInfo>>('tableRef');
const [JobDetailDrawerComp, jobDrawerApi] = useVbenDrawer({
  connectedComponent: JobDetailDrawer,
});
const [TriggerJobModalComp, triggerModalApi] = useVbenModal({
  connectedComponent: TriggerJobModal,
});
const [JobFormModalComp, jobFormApi] = useVbenModal({
  connectedComponent: JobFormModal,
});
const groupOptions = ref<{ label: string; value: string }[]>([]);
const selectedGroup = ref<string>();
const manageable = ref(true);
const busy = ref(false);

const manageHint = computed(() =>
  manageable.value ? '' : t('pages.monitor.scheduler.job.manageHint'),
);

/** 自定义任务展示名优先（执行端未同步时也有可读名称） */
function displayNameOf(row: JobInfo): string {
  return row.displayName ?? row.name;
}

function isCustom(row: JobInfo): boolean {
  return row.source === 'custom' || !!row.jobId;
}

function customSyncState(row: JobInfo): null | string {
  return isCustom(row) ? (row.syncState ?? 'pending') : null;
}

function syncStateMetaOf(
  row: JobInfo,
): null | { color: string; label: string } {
  const state = customSyncState(row);
  if (!state) {
    return null;
  }
  const color =
    state === 'synced' ? 'green' : state === 'pending' ? 'orange' : 'red';
  return { color, label: t(syncStateLabel[state] ?? state) };
}

async function reload() {
  await tableRef.value?.commitProxy('query');
}

function formatTime(value?: null | string) {
  return value ? dayjs(value).format('YYYY-MM-DD HH:mm:ss') : '-';
}

function formatPlan(cron?: null | string, intervalSeconds?: null | number) {
  if (cron) {
    return cron;
  }
  return intervalSeconds
    ? t('pages.monitor.scheduler.format.everySeconds', {
        seconds: intervalSeconds,
      })
    : '-';
}

function openDetail(row: JobInfo) {
  jobDrawerApi.setData({ record: row });
  jobDrawerApi.open();
}

/** 深链到 AI 对话并预置任务上下文（不直接发送，由用户确认） */
function askAi(row: JobInfo) {
  void router.push(aiChatRoute(buildJobAskPrompt(row)));
}

function openTrigger(row: JobInfo) {
  triggerModalApi.setData({ record: row });
  triggerModalApi.open();
}

function openAddJob() {
  jobFormApi.setData({ record: null });
  jobFormApi.open();
}

function openEditJob(row: JobInfo) {
  jobFormApi.setData({ record: row });
  jobFormApi.open();
}

function handleDeleteCustom(row: JobInfo) {
  const jobId = row.jobId;
  if (!jobId) {
    window.message.error(t('pages.monitor.scheduler.job.customOnly'));
    return;
  }
  window.modal.confirm({
    title: t('pages.monitor.scheduler.job.deleteConfirm', {
      name: displayNameOf(row),
    }),
    okType: 'danger',
    onOk: async () => {
      busy.value = true;
      try {
        await deleteCustomJob(jobId);
        window.message.success(
          t('pages.monitor.scheduler.job.deleteSuccess', {
            name: displayNameOf(row),
          }),
        );
        await reload();
      } catch (caught) {
        window.message.error(
          errorMessage(caught, t('pages.monitor.scheduler.job.deleteFailed')),
        );
      } finally {
        busy.value = false;
      }
    },
  });
}

async function toggleCustomJob(row: JobInfo) {
  const jobId = row.jobId;
  if (!jobId) {
    return;
  }
  busy.value = true;
  try {
    if (row.paused) {
      await resumeCustomJob(jobId);
    } else {
      await pauseCustomJob(jobId);
    }
    await reload();
  } catch (caught) {
    window.message.error(
      errorMessage(caught, t('pages.monitor.scheduler.job.actionFailed')),
    );
  } finally {
    busy.value = false;
  }
}

async function handlePauseGroup() {
  if (!selectedGroup.value) {
    return;
  }
  busy.value = true;
  try {
    await pauseJobs(selectedGroup.value);
    window.message.success(
      t('pages.monitor.scheduler.job.pausedGroupSuccess', {
        group: selectedGroup.value,
      }),
    );
    await reload();
  } finally {
    busy.value = false;
  }
}

async function handleResumeGroup() {
  if (!selectedGroup.value) {
    return;
  }
  busy.value = true;
  try {
    await resumeJobs(selectedGroup.value);
    window.message.success(
      t('pages.monitor.scheduler.job.resumedGroupSuccess', {
        group: selectedGroup.value,
      }),
    );
    await reload();
  } finally {
    busy.value = false;
  }
}

async function handleToggleJob(row: JobInfo) {
  busy.value = true;
  try {
    if (row.paused) {
      await resumeJob(row.name, row.group);
      window.message.success(
        t('pages.monitor.scheduler.job.resumedJobSuccess', { name: row.name }),
      );
    } else {
      await pauseJob(row.name, row.group);
      window.message.success(
        t('pages.monitor.scheduler.job.pausedJobSuccess', { name: row.name }),
      );
    }
    await reload();
  } finally {
    busy.value = false;
  }
}
</script>

<template>
  <div class="flex h-full min-h-0 flex-col gap-3">
    <Alert
      class="shrink-0"
      type="info"
      :message="$t('pages.monitor.scheduler.job.codeDefinedTip')"
      show-icon
    />
    <Alert
      v-if="!manageable"
      class="shrink-0"
      type="warning"
      :message="manageHint"
      show-icon
    />
    <div
      class="border-border bg-card min-h-0 flex-1 overflow-hidden rounded-lg border"
    >
      <VxeGrid
        ref="tableRef"
        class="pt-0 pb-2"
        v-bind="gridOptions"
        v-on="gridEvents"
      >
        <template #toolbar-left>
          <div class="text-[16px] font-medium">
            {{ $t('pages.monitor.scheduler.job.list') }}
          </div>
        </template>
        <template #toolbar-right>
          <div class="flex items-center gap-2">
            <FormSelect
              v-model:value="selectedGroup"
              :options="groupOptions"
              class="w-[160px]"
              :placeholder="$t('pages.monitor.scheduler.job.selectGroup')"
            />
            <Popconfirm
              :title="
                $t('pages.monitor.scheduler.job.pauseGroupConfirm', {
                  group: selectedGroup ?? '',
                })
              "
              :disabled="!selectedGroup || !manageable || busy"
              @confirm="handlePauseGroup"
            >
              <Button
                v-access:code="['monitor:job:pause']"
                :disabled="!selectedGroup || !manageable || busy"
                :icon="h(PauseCircleOutlined)"
              >
                {{ $t('pages.monitor.scheduler.job.pauseGroup') }}
              </Button>
            </Popconfirm>
            <Popconfirm
              :title="
                $t('pages.monitor.scheduler.job.resumeGroupConfirm', {
                  group: selectedGroup ?? '',
                })
              "
              :disabled="!selectedGroup || !manageable || busy"
              @confirm="handleResumeGroup"
            >
              <Button
                v-access:code="['monitor:job:resume']"
                :disabled="!selectedGroup || !manageable || busy"
                :icon="h(PlayCircleOutlined)"
              >
                {{ $t('pages.monitor.scheduler.job.resumeGroup') }}
              </Button>
            </Popconfirm>
            <Button
              v-access:code="['monitor:job:add']"
              :icon="h(PlusOutlined)"
              @click="openAddJob"
            >
              {{ $t('pages.monitor.scheduler.job.add') }}
            </Button>
            <ExportButton
              :api="jobExport"
              :file-name="$t('pages.monitor.scheduler.job.list')"
              :permission="['monitor:job:list']"
            />
            <Button :icon="h(ReloadOutlined)" @click="reload">
              {{ $t('pages.common.refresh') }}
            </Button>
          </div>
        </template>
        <template #source="{ row }">
          <div class="flex flex-col items-start gap-1">
            <Tag :color="isCustom(row) ? 'green' : 'default'">
              {{
                $t(
                  isCustom(row)
                    ? 'pages.monitor.scheduler.job.sourceCustom'
                    : 'pages.monitor.scheduler.job.sourceSystem',
                )
              }}
            </Tag>
            <Tag
              v-if="syncStateMetaOf(row)"
              :color="syncStateMetaOf(row)?.color"
            >
              {{ syncStateMetaOf(row)?.label }}
            </Tag>
          </div>
        </template>
        <template #triggerType="{ row }">
          {{ $t(triggerTypeLabel[row.triggerType as JobInfo['triggerType']]) }}
        </template>
        <template #plan="{ row }">
          {{ formatPlan(row.cron, row.intervalSeconds) }}
        </template>
        <template #nextFireTime="{ row }">
          {{ formatTime(row.nextFireTime) }}
        </template>
        <template #status="{ row }">
          <Tooltip
            v-if="!row.registered"
            :title="$t('pages.monitor.scheduler.enum.unregisteredHint')"
          >
            <Tag color="red">
              {{ $t('pages.monitor.scheduler.enum.unregistered') }}
            </Tag>
          </Tooltip>
          <Tag v-else-if="!row.manageable">
            {{ $t('pages.monitor.scheduler.enum.observeOnly') }}
          </Tag>
          <Tag v-else-if="!row.scheduled">
            {{ $t('pages.monitor.scheduler.enum.manualOnly') }}
          </Tag>
          <Tooltip
            v-else-if="row.triggerState === 'ERROR'"
            :title="$t('pages.monitor.scheduler.enum.triggerErrorHint')"
          >
            <Tag color="red">
              {{ $t('pages.monitor.scheduler.enum.triggerError') }}
            </Tag>
          </Tooltip>
          <Tag v-else-if="row.triggerState === 'BLOCKED'" color="orange">
            {{ $t('pages.monitor.scheduler.enum.triggerStateBlocked') }}
          </Tag>
          <Tag v-else-if="row.triggerState === 'COMPLETE'" color="default">
            {{ $t('pages.monitor.scheduler.enum.triggerStateComplete') }}
          </Tag>
          <Tag v-else :color="row.paused ? 'orange' : 'green'">
            {{
              $t(
                row.paused
                  ? 'pages.monitor.scheduler.enum.paused'
                  : 'pages.monitor.scheduler.enum.running',
              )
            }}
          </Tag>
        </template>
        <template #retry="{ row }">
          {{
            $t('pages.monitor.scheduler.format.retry', {
              times: row.maxRetryTimes,
              interval: row.retryInterval,
            })
          }}
        </template>
        <template #action="{ row }">
          <div class="flex items-center gap-1">
            <action-button
              v-if="isCustom(row)"
              v-access:code="['monitor:job:edit']"
              :disabled="busy"
              @click="openEditJob(row)"
            >
              {{ $t('pages.monitor.scheduler.job.edit') }}
            </action-button>
            <action-button
              v-if="isCustom(row)"
              v-access:code="['monitor:job:remove']"
              :disabled="busy"
              @click="handleDeleteCustom(row)"
            >
              {{ $t('pages.monitor.scheduler.job.remove') }}
            </action-button>
            <Tooltip
              v-if="isCustom(row) && customSyncState(row) !== 'synced'"
              :title="$t('pages.monitor.scheduler.job.syncDisabledHint')"
            >
              <span>
                <action-button v-access:code="['monitor:job:trigger']" disabled>
                  {{ $t('pages.monitor.scheduler.job.trigger') }}
                </action-button>
              </span>
            </Tooltip>
            <action-button
              v-else
              v-access:code="['monitor:job:trigger']"
              :disabled="!manageable || !row.registered"
              @click="openTrigger(row)"
            >
              {{ $t('pages.monitor.scheduler.job.trigger') }}
            </action-button>
            <!-- 暂停/恢复是独立权限码：合并成一个按钮会让只有 resume 的角色看不到入口 -->
            <action-button
              v-if="row.paused"
              v-access:code="['monitor:job:resume']"
              :disabled="
                isCustom(row)
                  ? busy
                  : !manageable || busy || !row.scheduled || !row.registered
              "
              @click="
                isCustom(row) ? toggleCustomJob(row) : handleToggleJob(row)
              "
            >
              {{ $t('pages.monitor.scheduler.job.resume') }}
            </action-button>
            <action-button
              v-else
              v-access:code="['monitor:job:pause']"
              :disabled="
                isCustom(row)
                  ? busy
                  : !manageable || busy || !row.scheduled || !row.registered
              "
              @click="
                isCustom(row) ? toggleCustomJob(row) : handleToggleJob(row)
              "
            >
              {{ $t('pages.monitor.scheduler.job.pause') }}
            </action-button>
            <action-button @click="openDetail(row)">
              {{ $t('pages.monitor.scheduler.job.detail') }}
            </action-button>
            <action-button
              v-access:code="['ai:chat:use']"
              :icon="h(RobotOutlined)"
              @click="askAi(row)"
            >
              {{ $t('pages.monitor.scheduler.job.askAi') }}
            </action-button>
            <action-button
              v-access:code="['monitor:jobLog:list']"
              @click="emit('filterJob', row.name)"
            >
              {{ $t('pages.monitor.scheduler.job.logs') }}
            </action-button>
          </div>
        </template>
      </VxeGrid>
    </div>
    <JobDetailDrawerComp />
    <TriggerJobModalComp />
    <JobFormModalComp @reload="reload" />
  </div>
</template>
