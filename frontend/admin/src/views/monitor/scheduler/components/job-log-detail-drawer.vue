<script setup lang="tsx">
import type { JobLog } from '@/api/monitor/joblog/model';
import type { DescriptionsProps } from 'antdv-next';

import { computed, shallowRef } from 'vue';

import { useVbenDrawer } from '@/components';
import { DictEnum } from '@/constants';
import { formatDateTime } from '@/utils';
import { renderDict } from '@/utils/render';
import { Descriptions } from 'antdv-next';

const [BasicDrawer, drawerApi] = useVbenDrawer({
  onOpenChange: handleOpenChange,
  onClosed() {
    currentLog.value = null;
  },
});

const currentLog = shallowRef<JobLog | null>(null);
function handleOpenChange(open: boolean) {
  if (!open) {
    return null;
  }
  const { record } = drawerApi.getData() as { record: JobLog };
  currentLog.value = record;
}

const items = computed<DescriptionsProps['items']>(() => {
  if (!currentLog.value) {
    return [];
  }
  const data = currentLog.value;
  return [
    {
      label: '日志编号',
      content: data.jobLogId,
    },
    {
      label: '任务名称',
      content: data.jobName,
    },
    {
      label: '任务分组',
      content: data.jobGroup,
    },
    {
      label: '执行器',
      content: data.executorName,
    },
    {
      label: '日志类型',
      content: data.logType === 'misfire' ? 'misfire 补偿' : '执行',
    },
    {
      label: '执行状态',
      content: renderDict(data.status, DictEnum.SYS_COMMON_STATUS),
    },
    {
      label: '任务参数',
      content: (
        <div class="max-h-[200px] overflow-y-auto break-all">
          {data.jobParams || '-'}
        </div>
      ),
    },
    {
      label: '执行消息',
      content: (
        <div class="max-h-[200px] overflow-y-auto break-all">
          {data.jobMessage || '-'}
        </div>
      ),
    },
    data.exceptionInfo
      ? {
          label: '异常信息',
          content: (
            <div class="max-h-[300px] overflow-auto font-semibold break-all whitespace-pre-wrap text-red-600">
              {data.exceptionInfo}
            </div>
          ),
        }
      : undefined,
    {
      label: '开始时间',
      content: formatDateTime(data.startTime),
    },
    {
      label: '结束时间',
      content: formatDateTime(data.stopTime),
    },
    {
      label: '执行耗时',
      content: `${data.costTime} ms`,
    },
  ].filter(Boolean) as DescriptionsProps['items'];
});
</script>

<template>
  <BasicDrawer :footer="false" :size="600" title="查看调度日志">
    <Descriptions
      :classes="{ label: 'min-w-[120px]' }"
      :column="1"
      :items="items"
      bordered
      size="small"
    />
  </BasicDrawer>
</template>
