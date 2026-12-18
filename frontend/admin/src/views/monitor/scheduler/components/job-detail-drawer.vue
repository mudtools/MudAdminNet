<script setup lang="ts">
import type { JobInfo } from '@/api/monitor/job/model';
import type { DescriptionsProps } from 'antdv-next';

import { computed, shallowRef } from 'vue';

import { useVbenDrawer } from '@/components';
import { dictLabel, getDictOptions } from '@/utils/dict';
import { DictEnum } from '@mud/foundation';
import { useI18n } from '@mud/ui/locales';
import { Descriptions } from 'antdv-next';
import dayjs from 'dayjs';

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, number | string>) => string;
};

const [BasicDrawer, drawerApi] = useVbenDrawer({
  onOpenChange: handleOpenChange,
  onClosed() {
    currentJob.value = null;
  },
});

const currentJob = shallowRef<JobInfo | null>(null);

/** 触发类型与同步状态文案集中在字典，避免抽屉与列表各维护一份映射 */
const triggerTypeOptions = computed(() =>
  getDictOptions(DictEnum.SCHED_TRIGGER_TYPE),
);
const syncStateOptions = computed(() =>
  getDictOptions(DictEnum.SCHED_JOB_SYNC_STATE),
);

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

function triggerStateText(value?: null | string) {
  switch (value) {
    case 'BLOCKED':
      return t('pages.monitor.scheduler.enum.triggerStateBlocked');
    case 'COMPLETE':
      return t('pages.monitor.scheduler.enum.triggerStateComplete');
    case 'ERROR':
      return t('pages.monitor.scheduler.enum.triggerStateError');
    case 'NORMAL':
      return t('pages.monitor.scheduler.enum.triggerStateNormal');
    case 'PAUSED':
      return t('pages.monitor.scheduler.enum.triggerStatePaused');
    default:
      return value || '-';
  }
}

const items = computed<DescriptionsProps['items']>(() => {
  const job = currentJob.value;
  if (!job) {
    return [];
  }
  return [
    {
      label: t('pages.monitor.scheduler.job.name'),
      content: job.displayName ?? job.name,
    },
    ...(job.jobKey
      ? [
          {
            label: t('pages.monitor.scheduler.job.jobKey'),
            content: job.jobKey,
          },
        ]
      : []),
    { label: t('pages.monitor.scheduler.job.group'), content: job.group },
    { label: t('pages.monitor.scheduler.job.executor'), content: job.executor },
    ...(job.source === 'custom'
      ? [
          {
            label: t('pages.monitor.scheduler.job.source'),
            content: t('pages.monitor.scheduler.job.sourceCustom'),
          },
          {
            label: t('pages.monitor.scheduler.job.syncState'),
            content: job.syncState
              ? dictLabel(syncStateOptions.value, job.syncState)
              : '-',
          },
        ]
      : []),
    {
      label: t('pages.monitor.scheduler.job.description'),
      content: job.description || '-',
    },
    {
      label: t('pages.monitor.scheduler.job.triggerType'),
      content: dictLabel(triggerTypeOptions.value, job.triggerType),
    },
    {
      label: t('pages.monitor.scheduler.job.plan'),
      content:
        job.cron ??
        (job.intervalSeconds
          ? t('pages.monitor.scheduler.format.everySeconds', {
              seconds: job.intervalSeconds,
            })
          : '-'),
    },
    {
      label: t('pages.monitor.scheduler.job.timezone'),
      content: 'Asia/Shanghai',
    },
    {
      label: t('pages.monitor.scheduler.job.nextFireTime'),
      content: formatTime(job.nextFireTime),
    },
    {
      label: t('pages.monitor.scheduler.job.jobParams'),
      content: job.jobParams || '-',
    },
    {
      label: t('pages.monitor.scheduler.job.registration'),
      content: job.registered
        ? t('pages.monitor.scheduler.enum.registered')
        : t('pages.monitor.scheduler.enum.unregisteredHint'),
    },
    {
      label: t('pages.common.status'),
      content: !job.registered
        ? t('pages.monitor.scheduler.enum.unregistered')
        : !job.scheduled
          ? t('pages.monitor.scheduler.enum.manualOnly')
          : job.paused
            ? t('pages.monitor.scheduler.enum.paused')
            : t('pages.monitor.scheduler.enum.running'),
    },
    {
      label: t('pages.monitor.scheduler.job.scheduledTrigger'),
      content: job.scheduled
        ? t('pages.monitor.scheduler.enum.yes')
        : t('pages.monitor.scheduler.enum.no'),
    },
    {
      label: t('pages.monitor.scheduler.job.triggerState'),
      content: triggerStateText(job.triggerState),
    },
    {
      label: t('pages.monitor.scheduler.job.retryPolicy'),
      content: t('pages.monitor.scheduler.format.retry', {
        times: job.maxRetryTimes,
        interval: job.retryInterval,
      }),
    },
    {
      label: t('pages.monitor.scheduler.job.host'),
      content: job.manageable
        ? t('pages.monitor.scheduler.job.hostManageable')
        : t('pages.monitor.scheduler.job.hostObserveOnly'),
    },
  ];
});
</script>

<template>
  <BasicDrawer
    :footer="false"
    :size="560"
    :title="$t('pages.monitor.scheduler.job.detailTitle')"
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
