<script setup lang="ts">
import type { JobInfo } from '@/api/monitor/job/model';
import type {
  VxeGridInstance,
  VxeGridListeners,
  VxeGridProps,
} from 'vxe-table';

import { computed, ref, useTemplateRef } from 'vue';

import {
  jobExport,
  jobList,
  pauseJob,
  pauseJobs,
  resumeJob,
  resumeJobs,
} from '@/api/monitor/job';
import { ExportButton, useVbenDrawer, useVbenModal } from '@/components';
import { FormSelect } from '@/components/global/form';
import { withDefaultVxeGridOptions } from '@/components/vxe-table';
import { Alert, Button, Popconfirm, Tag } from 'antdv-next';
import dayjs from 'dayjs';
import { VxeGrid } from 'vxe-table';

import JobDetailDrawer from './job-detail-drawer.vue';
import TriggerJobModal from './trigger-job-modal.vue';

const emit = defineEmits<{
  /** 查看某任务的执行历史 */
  filterJob: [jobName: string];
}>();

const triggerTypeLabel: Record<JobInfo['triggerType'], string> = {
  cron: 'Cron',
  interval: '固定间隔',
  manual: '仅手动',
};

const columns: VxeGridProps['columns'] = [
  { field: 'name', title: '任务名称', minWidth: 180 },
  { field: 'group', title: '分组', width: 110 },
  { field: 'description', title: '说明', minWidth: 180 },
  {
    field: 'jobParams',
    title: '任务参数',
    minWidth: 160,
    showOverflow: 'tooltip',
    formatter: ({ cellValue }) => cellValue || '-',
  },
  {
    field: 'triggerType',
    title: '触发方式',
    width: 100,
    slots: { default: 'triggerType' },
  },
  { field: 'plan', title: '计划', minWidth: 150, slots: { default: 'plan' } },
  {
    field: 'nextFireTime',
    title: '下次触发',
    width: 160,
    slots: { default: 'nextFireTime' },
  },
  { field: 'paused', title: '状态', width: 100, slots: { default: 'status' } },
  { field: 'retry', title: '重试', width: 120, slots: { default: 'retry' } },
  {
    field: 'action',
    fixed: 'right',
    slots: { default: 'action' },
    title: '操作',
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
const groupOptions = ref<{ label: string; value: string }[]>([]);
const selectedGroup = ref<string>();
const manageable = ref(true);
const busy = ref(false);

const manageHint = computed(() =>
  manageable.value
    ? ''
    : '当前为内存调度模式（Scheduling:UseAdoStore=false）：管理端与执行端不是同一个 JobStore，触发/暂停/恢复不会生效，已为你置灰。',
);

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
  return intervalSeconds ? `每 ${intervalSeconds}s` : '-';
}

function openDetail(row: JobInfo) {
  jobDrawerApi.setData({ record: row });
  jobDrawerApi.open();
}

function openTrigger(row: JobInfo) {
  triggerModalApi.setData({ record: row });
  triggerModalApi.open();
}

async function handlePauseGroup() {
  if (!selectedGroup.value) {
    return;
  }
  busy.value = true;
  try {
    await pauseJobs(selectedGroup.value);
    window.message.success(`已暂停分组 ${selectedGroup.value} 的触发器`);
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
    window.message.success(`已恢复分组 ${selectedGroup.value} 的触发器`);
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
      window.message.success(`已恢复任务 ${row.name}`);
    } else {
      await pauseJob(row.name, row.group);
      window.message.success(`已暂停任务 ${row.name}`);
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
      message="任务由代码定义（JobExecutor）；此页只管理触发器运行态，新增或修改作业需发布新版本。"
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
          <div class="text-[16px] font-medium">调度任务</div>
        </template>
        <template #toolbar-right>
          <div class="flex items-center gap-2">
            <FormSelect
              v-model:value="selectedGroup"
              :options="groupOptions"
              class="w-[160px]"
              placeholder="选择分组"
            />
            <Popconfirm
              :title="`确认暂停分组[${selectedGroup}]下的全部触发器?`"
              :disabled="!selectedGroup || !manageable || busy"
              @confirm="handlePauseGroup"
            >
              <Button
                v-access:code="['monitor:job:pause']"
                :disabled="!selectedGroup || !manageable || busy"
              >
                暂停该分组
              </Button>
            </Popconfirm>
            <Popconfirm
              :title="`确认恢复分组[${selectedGroup}]下的全部触发器?`"
              :disabled="!selectedGroup || !manageable || busy"
              @confirm="handleResumeGroup"
            >
              <Button
                v-access:code="['monitor:job:resume']"
                :disabled="!selectedGroup || !manageable || busy"
              >
                恢复该分组
              </Button>
            </Popconfirm>
            <ExportButton
              :api="jobExport"
              file-name="调度任务"
              :permission="['monitor:job:list']"
            />
            <Button @click="reload">刷新</Button>
          </div>
        </template>
        <template #triggerType="{ row }">
          {{ triggerTypeLabel[row.triggerType as JobInfo['triggerType']] }}
        </template>
        <template #plan="{ row }">
          {{ formatPlan(row.cron, row.intervalSeconds) }}
        </template>
        <template #nextFireTime="{ row }">
          {{ formatTime(row.nextFireTime) }}
        </template>
        <template #status="{ row }">
          <Tag v-if="!row.registered" color="red">未注册</Tag>
          <Tag v-else-if="!row.manageable">仅观察</Tag>
          <Tag v-else-if="!row.scheduled">仅手动</Tag>
          <Tag v-else :color="row.paused ? 'orange' : 'green'">
            {{ row.paused ? '已暂停' : '运行中' }}
          </Tag>
        </template>
        <template #retry="{ row }">
          {{ row.maxRetryTimes }} 次 / {{ row.retryInterval }}s
        </template>
        <template #action="{ row }">
          <div class="flex items-center gap-1">
            <action-button
              v-access:code="['monitor:job:trigger']"
              :disabled="!manageable || !row.registered"
              @click="openTrigger(row)"
            >
              触发
            </action-button>
            <!-- 暂停/恢复是独立权限码：合并成一个按钮会让只有 resume 的角色看不到入口 -->
            <action-button
              v-if="row.paused"
              v-access:code="['monitor:job:resume']"
              :disabled="
                !manageable || busy || !row.scheduled || !row.registered
              "
              @click="handleToggleJob(row)"
            >
              恢复
            </action-button>
            <action-button
              v-else
              v-access:code="['monitor:job:pause']"
              :disabled="
                !manageable || busy || !row.scheduled || !row.registered
              "
              @click="handleToggleJob(row)"
            >
              暂停
            </action-button>
            <action-button @click="openDetail(row)">详情</action-button>
            <action-button
              v-access:code="['monitor:jobLog:list']"
              @click="emit('filterJob', row.name)"
            >
              日志
            </action-button>
          </div>
        </template>
      </VxeGrid>
    </div>
    <JobDetailDrawerComp />
    <TriggerJobModalComp />
  </div>
</template>
