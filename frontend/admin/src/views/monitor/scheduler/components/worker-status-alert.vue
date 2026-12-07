<script setup lang="ts">
import type { JobInstance, JobOverview } from '@/api/monitor/job/model';

import { computed, ref, watch } from 'vue';

import { jobInstances } from '@/api/monitor/job';
import { useI18n } from '@mud/ui/locales';
import { Alert, Button, message } from 'antdv-next';
import dayjs from 'dayjs';

const props = defineProps<{
  /** 执行端运行态（来自 GET /monitor/job/overview 的 workerStatus；online 时父级不渲染本组件） */
  status: Exclude<JobOverview['workerStatus'], 'online'>;
}>();

const emit = defineEmits<{
  /** 跳转到「实例」Tab 复核心跳明细 */
  viewInstances: [];
}>();

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, number | string>) => string;
};

/** 失联态补充最后心跳时间（取 worker 角色记录的最大心跳；查询失败降级为无时间文案） */
const lastHeartbeatAt = ref<null | string>(null);

watch(
  () => props.status,
  async (status) => {
    if (status !== 'offline') {
      lastHeartbeatAt.value = null;
      return;
    }

    try {
      const instances: JobInstance[] = await jobInstances();
      const workerHeartbeats = instances
        .filter((instance) => instance.role === 'worker')
        .map((instance) => instance.lastHeartbeatAt)
        .filter((value): value is string => Boolean(value));
      lastHeartbeatAt.value =
        workerHeartbeats.reduce(
          (latest, current) => (current > latest ? current : latest),
          '',
        ) || null;
    } catch {
      lastHeartbeatAt.value = null;
    }
  },
  { immediate: true },
);

const alertType = computed(() => {
  switch (props.status) {
    case 'noRecord': {
      return 'error' as const;
    }
    case 'offline': {
      return 'warning' as const;
    }
    default: {
      return 'info' as const;
    }
  }
});

const messageText = computed(() => {
  switch (props.status) {
    case 'noRecord': {
      return t('pages.monitor.scheduler.workerStatus.noRecord');
    }
    case 'offline': {
      return lastHeartbeatAt.value
        ? t('pages.monitor.scheduler.workerStatus.offlineWithTime', {
            time: formatTime(lastHeartbeatAt.value),
          })
        : t('pages.monitor.scheduler.workerStatus.offline');
    }
    default: {
      return t('pages.monitor.scheduler.workerStatus.undetectable');
    }
  }
});

/** 单机注册表（undetectable）不做"启动引导"：无法证明执行端未启动，只提示能力边界 */
const withActions = computed(() => props.status !== 'undetectable');

const devCommands = computed(() => [
  {
    label: t('pages.monitor.scheduler.workerStatus.devCommandLabel'),
    command: t('pages.monitor.scheduler.workerStatus.devCommand'),
  },
  {
    label: t('pages.monitor.scheduler.workerStatus.appHostLabel'),
    command: t('pages.monitor.scheduler.workerStatus.appHostCommand'),
  },
]);

function formatTime(value: string) {
  return dayjs(value).format('YYYY-MM-DD HH:mm:ss');
}

async function copyText(text: string) {
  try {
    await navigator.clipboard.writeText(text);
    message.success(t('pages.monitor.scheduler.workerStatus.copied'));
  } catch {
    message.error(t('pages.monitor.scheduler.workerStatus.copyFailed'));
  }
}
</script>

<template>
  <Alert :type="alertType" :message="messageText" show-icon>
    <template v-if="withActions" #description>
      <div class="flex flex-col gap-2">
        <template v-if="status === 'noRecord'">
          <div
            v-for="item of devCommands"
            :key="item.command"
            class="flex flex-col gap-1"
          >
            <div class="text-muted-foreground text-xs">{{ item.label }}</div>
            <div
              class="border-border bg-card flex items-center justify-between gap-2 rounded border px-2 py-1"
            >
              <code class="text-xs">{{ item.command }}</code>
              <Button size="small" @click="copyText(item.command)">
                {{ $t('pages.monitor.scheduler.workerStatus.copy') }}
              </Button>
            </div>
          </div>
          <div class="text-muted-foreground text-xs">
            {{ $t('pages.monitor.scheduler.workerStatus.productionHint') }}
          </div>
        </template>
        <div>
          <Button size="small" @click="emit('viewInstances')">
            {{ $t('pages.monitor.scheduler.workerStatus.viewInstances') }}
          </Button>
        </div>
      </div>
    </template>
  </Alert>
</template>
