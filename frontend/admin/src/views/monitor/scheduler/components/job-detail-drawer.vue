<script setup lang="ts">
import type { JobInfo } from '@/api/monitor/job/model';
import type { DescriptionsProps } from 'antdv-next';

import { computed, shallowRef } from 'vue';

import { useVbenDrawer } from '@/components';
import { Descriptions } from 'antdv-next';
import dayjs from 'dayjs';

const [BasicDrawer, drawerApi] = useVbenDrawer({
  onOpenChange: handleOpenChange,
  onClosed() {
    currentJob.value = null;
  },
});

const currentJob = shallowRef<JobInfo | null>(null);
function handleOpenChange(open: boolean) {
  if (!open) {
    return null;
  }
  const { record } = drawerApi.getData() as { record: JobInfo };
  currentJob.value = record;
}

function formatTime(value?: null | string) {
  return value ? dayjs(value).format('YYYY-MM-DD HH:mm:ss') : '-';
}

const items = computed<DescriptionsProps['items']>(() => {
  const job = currentJob.value;
  if (!job) {
    return [];
  }
  return [
    { label: '任务名称', content: job.name },
    { label: '分组', content: job.group },
    { label: '执行器', content: job.executor },
    { label: '说明', content: job.description || '-' },
    {
      label: '触发方式',
      content:
        { cron: 'Cron', interval: '固定间隔', manual: '仅手动' }[
          job.triggerType
        ] ?? job.triggerType,
    },
    {
      label: '计划',
      content:
        job.cron ?? (job.intervalSeconds ? `每 ${job.intervalSeconds}s` : '-'),
    },
    { label: '下次触发', content: formatTime(job.nextFireTime) },
    {
      label: '任务参数',
      content: job.jobParams || '-',
    },
    {
      label: '执行端注册',
      content: job.registered ? '已注册' : '未注册（触发/暂停不生效）',
    },
    {
      label: '状态',
      content: !job.registered
        ? '未注册'
        : !job.scheduled
          ? '仅手动'
          : job.paused
            ? '已暂停'
            : '运行中',
    },
    { label: '已登记触发器', content: job.scheduled ? '是' : '否' },
    {
      label: '重试策略',
      content: `${job.maxRetryTimes} 次 / ${job.retryInterval}s`,
    },
    {
      label: '调度宿主',
      content: job.manageable
        ? '可管理（AdoJobStore 共享）'
        : '仅观察（内存 JobStore）',
    },
  ];
});
</script>

<template>
  <BasicDrawer :footer="false" :size="560" title="任务详情">
    <Descriptions
      :classes="{ label: 'min-w-[120px]' }"
      :column="1"
      :items="items"
      bordered
      size="small"
    />
  </BasicDrawer>
</template>
