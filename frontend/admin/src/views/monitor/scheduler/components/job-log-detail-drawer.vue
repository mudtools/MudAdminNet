<script setup lang="tsx">
import type { JobLog } from '@/api/monitor/joblog/model';
import type { DescriptionsProps } from 'antdv-next';

import { computed, shallowRef } from 'vue';

import { useVbenDrawer } from '@/components';
import { renderDict } from '@/utils/render';
import { DictEnum, formatDateTime } from '@mud/foundation';
import { useI18n } from '@mud/ui/locales';
import { Descriptions } from 'antdv-next';

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, number | string>) => string;
};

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

function misfireReasonText(value?: null | string) {
  switch (value) {
    case 'job_in_execution':
      return t('pages.monitor.scheduler.log.misfireReasonJobInExecution');
    case 'scheduler_not_running':
      return t('pages.monitor.scheduler.log.misfireReasonSchedulerNotRunning');
    case 'unknown':
      return t('pages.monitor.scheduler.log.misfireReasonUnknown');
    default:
      return value || '-';
  }
}

const items = computed<DescriptionsProps['items']>(() => {
  if (!currentLog.value) {
    return [];
  }
  const data = currentLog.value;
  return [
    {
      label: t('pages.monitor.scheduler.log.logId'),
      content: data.jobLogId,
    },
    {
      label: t('pages.monitor.scheduler.log.jobName'),
      content: data.jobDisplayName ?? data.jobName,
    },
    {
      label: t('pages.monitor.scheduler.log.jobGroup'),
      content: data.jobGroup,
    },
    {
      label: t('pages.monitor.scheduler.job.executor'),
      content: data.executorName,
    },
    {
      label: t('pages.monitor.scheduler.log.logType'),
      content:
        data.logType === 'misfire'
          ? t('pages.monitor.scheduler.enum.logTypeMisfire')
          : t('pages.monitor.scheduler.enum.logTypeExecution'),
    },
    {
      label: t('pages.monitor.scheduler.log.executionStatus'),
      content: renderDict(data.status, DictEnum.SYS_COMMON_STATUS),
    },
    data.logType === 'misfire'
      ? {
          label: t('pages.monitor.scheduler.log.misfireReasonCode'),
          content: misfireReasonText(data.misfireReasonCode),
        }
      : undefined,
    data.logType === 'misfire'
      ? {
          label: t('pages.monitor.scheduler.log.misfireCount'),
          content:
            data.misfireCount === null || data.misfireCount === undefined
              ? '-'
              : String(data.misfireCount),
        }
      : undefined,
    data.logType === 'misfire' && data.lastMisfireTime
      ? {
          label: t('pages.monitor.scheduler.log.lastMisfireTime'),
          content: formatDateTime(data.lastMisfireTime),
        }
      : undefined,
    {
      label: t('pages.monitor.scheduler.job.jobParams'),
      content: (
        <div class="max-h-[200px] overflow-y-auto break-all">
          {data.jobParams || '-'}
        </div>
      ),
    },
    {
      label: t('pages.monitor.scheduler.log.jobMessage'),
      content: (
        <div class="max-h-[200px] overflow-y-auto break-all">
          {data.jobMessage || '-'}
        </div>
      ),
    },
    data.exceptionInfo
      ? {
          label: t('pages.monitor.scheduler.log.exceptionInfo'),
          content: (
            <div class="max-h-[300px] overflow-auto font-semibold break-all whitespace-pre-wrap text-red-600">
              {data.exceptionInfo}
            </div>
          ),
        }
      : undefined,
    {
      label: t('pages.monitor.scheduler.log.startTime'),
      content: formatDateTime(data.startTime),
    },
    {
      label: t('pages.monitor.scheduler.log.stopTime'),
      content: formatDateTime(data.stopTime),
    },
    {
      label: t('pages.monitor.scheduler.log.costTime'),
      content: `${data.costTime} ms`,
    },
  ].filter(Boolean) as DescriptionsProps['items'];
});
</script>

<template>
  <BasicDrawer
    :footer="false"
    :size="600"
    :title="$t('pages.monitor.scheduler.log.detailTitle')"
  >
    <Descriptions
      :classes="{ label: 'min-w-[120px]' }"
      :column="1"
      :items="items"
      bordered
      size="small"
    />
  </BasicDrawer>
</template>
