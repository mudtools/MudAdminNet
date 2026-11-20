<script setup lang="ts">
import type { JobInfo } from '@/api/monitor/job/model';
import type { VxeGridInstance, VxeGridListeners } from 'vxe-table';

import { ref, useTemplateRef } from 'vue';

import { jobList, pauseJobs, resumeJobs, triggerJob } from '@/api/monitor/job';
import { Page } from '@/components';
import { FormSelect } from '@/components/global/form';
import { withDefaultVxeGridOptions } from '@/components/vxe-table';
import { Button, Popconfirm } from 'antdv-next';
import { VxeGrid } from 'vxe-table';

import { columns } from './data';

const gridOptions = withDefaultVxeGridOptions<JobInfo>({
  columns,
  height: 'auto',
  keepSource: true,
  pagerConfig: {},
  proxyConfig: {
    showLoading: false,
    ajax: {
      query: async () => {
        const rows = await jobList();
        // 暂停/恢复按分组生效，分组随执行器列表刷新
        const groups = [...new Set(rows.map((row) => row.group))].sort();
        groupOptions.value = groups.map((group) => ({ label: group, value: group }));
        if (!selectedGroup.value || !groups.includes(selectedGroup.value)) {
          selectedGroup.value = groups[0];
        }
        return { rows, total: rows.length };
      },
    },
  },
  scrollY: { enabled: true, gt: 0 },
  rowConfig: { keyField: 'name' },
  toolbarConfig: {
    slots: { buttons: 'toolbar-left', tools: 'toolbar-right' },
  },
  id: 'monitor-job-index',
});

const gridEvents: VxeGridListeners = {};
const tableRef = useTemplateRef<VxeGridInstance<JobInfo>>('tableRef');
const groupOptions = ref<{ label: string; value: string }[]>([]);
const selectedGroup = ref<string>();

// 暂停/恢复按分组生效，分组取自当前执行器列表
async function reload() {
  await tableRef.value?.commitProxy('query');
}

async function handleTrigger(row: JobInfo) {
  await triggerJob({ name: row.name });
  window.message.success(`已触发执行器 ${row.name}`);
}

async function handlePause() {
  if (!selectedGroup.value) {
    return;
  }
  await pauseJobs(selectedGroup.value);
  window.message.success(`已暂停分组 ${selectedGroup.value} 的触发器`);
  await reload();
}

async function handleResume() {
  if (!selectedGroup.value) {
    return;
  }
  await resumeJobs(selectedGroup.value);
  window.message.success(`已恢复分组 ${selectedGroup.value} 的触发器`);
  await reload();
}
</script>

<template>
  <Page :auto-content-height="true">
    <div class="bg-card flex h-full flex-col overflow-hidden rounded-lg">
      <VxeGrid
        ref="tableRef"
        class="p-2 pt-0"
        v-bind="gridOptions"
        v-on="gridEvents"
      >
        <template #toolbar-left>
          <div class="text-[16px] font-medium">调度执行器</div>
        </template>
        <template #toolbar-right>
          <div class="flex items-center gap-2">
            <FormSelect
              v-model:value="selectedGroup"
              :options="groupOptions"
              class="w-[160px]"
              placeholder="选择分组"
            />
            <Button
              v-access:code="['monitor:job:pause']"
              :disabled="!selectedGroup"
              @click="handlePause"
            >
              暂停该分组
            </Button>
            <Button
              v-access:code="['monitor:job:resume']"
              :disabled="!selectedGroup"
              @click="handleResume"
            >
              恢复该分组
            </Button>
            <Button @click="reload">刷新</Button>
          </div>
        </template>
        <template #action="{ row }">
          <Popconfirm
            :title="`确认立即触发执行器[${row.name}]?`"
            placement="left"
            @confirm="handleTrigger(row)"
          >
            <action-button v-access:code="['monitor:job:trigger']">
              手动触发
            </action-button>
          </Popconfirm>
        </template>
      </VxeGrid>
    </div>
  </Page>
</template>
