<script setup lang="ts">
import type { ServerInfo } from '@/api/monitor/server/model';
import type { DescriptionsProps, TableProps } from 'antdv-next';

import { computed, h, onBeforeUnmount, onMounted, ref, watch } from 'vue';

import { serverInfo } from '@/api/monitor/server';
import { Page } from '@/components';
import { brandTokens } from '@mud/styles/theme';
import { useI18n } from '@mud/ui/locales';
import { useDocumentVisibility, useIntervalFn } from '@vueuse/core';
import { Alert, Button, Card, Descriptions, Table, Tag } from 'antdv-next';
import dayjs from 'dayjs';

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, number | string>) => string;
};

const refreshSeconds = 30;

const info = ref<ServerInfo>();
const loading = ref(false);
const errorMessage = ref('');
const lastLoadedAt = ref<string>();

const visibility = useDocumentVisibility();
const { pause, resume } = useIntervalFn(loadInfo, refreshSeconds * 1000, {
  immediate: false,
});

const runtimeItems = computed<DescriptionsProps['items']>(() => {
  const runtime = info.value?.runtime;
  if (!runtime) {
    return [];
  }
  return [
    {
      label: t('pages.monitor.server.runtimeMachineName'),
      content: runtime.machineName ?? '-',
    },
    {
      label: t('pages.monitor.server.runtimeFramework'),
      content: runtime.frameworkDescription ?? '-',
    },
    {
      label: t('pages.monitor.server.runtimeOs'),
      content: runtime.osDescription ?? '-',
    },
    {
      label: t('pages.monitor.server.runtimeArchitecture'),
      content: runtime.osArchitecture ?? '-',
    },
    {
      label: t('pages.monitor.server.runtimeProcessArchitecture'),
      content: runtime.processArchitecture ?? '-',
    },
    {
      label: t('pages.monitor.server.runtimeTimeZone'),
      content: runtime.timeZone ?? '-',
    },
    {
      label: t('pages.monitor.server.runtimeUptime'),
      content: formatDuration(runtime.uptimeSeconds),
    },
  ];
});

const processItems = computed<DescriptionsProps['items']>(() => {
  const process = info.value?.process;
  if (!process) {
    return [];
  }
  return [
    {
      label: t('pages.monitor.server.processWorkingSet'),
      content: formatBytes(process.workingSetBytes),
    },
    {
      label: t('pages.monitor.server.processPrivateMemory'),
      content: formatBytes(process.privateMemoryBytes),
    },
    {
      label: t('pages.monitor.server.processManagedHeap'),
      content: formatBytes(process.managedHeapBytes),
    },
    {
      label: t('pages.monitor.server.processThreadCount'),
      content: process.threadCount,
    },
    {
      label: t('pages.monitor.server.processHandleCount'),
      content: process.handleCount,
    },
  ];
});

const cpuItems = computed<DescriptionsProps['items']>(() => {
  const cpu = info.value?.cpu;
  if (!cpu) {
    return [];
  }
  return [
    {
      label: t('pages.monitor.server.cpuLogicalCores'),
      content: cpu.processorCount,
    },
    {
      label: t('pages.monitor.server.cpuAverageUsage'),
      content: `${cpu.averageUsagePercent.toFixed(1)}%`,
    },
    {
      label: t('pages.monitor.server.cpuTotalTime'),
      content: `${cpu.totalProcessorTimeSeconds.toFixed(1)}s`,
    },
  ];
});

const diskColumns = computed<TableProps['columns']>(() => [
  {
    dataIndex: 'name',
    title: t('pages.monitor.server.diskMountPoint'),
    width: 160,
  },
  {
    dataIndex: 'driveType',
    title: t('pages.monitor.server.diskType'),
    width: 100,
  },
  {
    dataIndex: 'format',
    title: t('pages.monitor.server.diskFormat'),
    width: 100,
  },
  {
    dataIndex: 'totalBytes',
    title: t('pages.monitor.server.diskTotal'),
    width: 110,
    render: (value: number) => formatBytes(value),
  },
  {
    dataIndex: 'freeBytes',
    title: t('pages.monitor.server.diskFree'),
    width: 110,
    render: (value: number) => formatBytes(value),
  },
  {
    dataIndex: 'usedPercent',
    title: t('pages.monitor.server.diskUsage'),
    width: 100,
    render: (value: number) =>
      h(
        'span',
        { style: { color: usageColor(value) } },
        `${value.toFixed(1)}%`,
      ),
  },
]);

const dependencyColumns = computed<TableProps['columns']>(() => [
  {
    dataIndex: 'name',
    title: t('pages.monitor.server.dependencyName'),
    width: 160,
  },
  {
    dataIndex: 'status',
    title: t('pages.common.status'),
    width: 100,
    render: (value: string) => {
      const meta = statusOf(value);
      return h(Tag, { color: meta.color }, () => meta.text);
    },
  },
  {
    dataIndex: 'description',
    title: t('pages.monitor.server.dependencyDescription'),
    ellipsis: true,
  },
  {
    dataIndex: 'durationMs',
    title: t('pages.monitor.server.dependencyDuration'),
    width: 90,
    render: (value: number) => `${value} ms`,
  },
]);

const degradedItems = computed(() =>
  (info.value?.dependencies ?? []).filter(
    (item) => item.status && item.status !== 'Healthy',
  ),
);

const hasDegradation = computed(
  () => Boolean(errorMessage.value) || degradedItems.value.length > 0,
);

async function loadInfo() {
  if (loading.value) {
    return;
  }
  loading.value = true;
  try {
    info.value = await serverInfo();
    errorMessage.value = '';
    lastLoadedAt.value = dayjs().format('YYYY-MM-DD HH:mm:ss');
  } catch {
    errorMessage.value = t('pages.monitor.server.loadFailed');
  } finally {
    loading.value = false;
  }
}

watch(visibility, (value) => {
  if (value === 'visible') {
    void loadInfo();
    resume();
  } else {
    pause();
  }
});

onMounted(async () => {
  await loadInfo();
  resume();
});

onBeforeUnmount(() => pause());

function formatBytes(value?: number) {
  if (!value || value < 0) {
    return '-';
  }
  const units = ['B', 'KB', 'MB', 'GB', 'TB'];
  let size = value;
  let index = 0;
  while (size >= 1024 && index < units.length - 1) {
    size /= 1024;
    index += 1;
  }
  return `${size.toFixed(index === 0 ? 0 : 1)} ${units[index]}`;
}

function formatDuration(seconds?: number) {
  if (!seconds || seconds < 0) {
    return '-';
  }
  const days = Math.floor(seconds / 86_400);
  const hours = Math.floor((seconds % 86_400) / 3600);
  const minutes = Math.floor((seconds % 3600) / 60);
  if (days > 0) {
    return t('pages.monitor.server.durationDaysHours', { days, hours });
  }
  if (hours > 0) {
    return t('pages.monitor.server.durationHoursMinutes', { hours, minutes });
  }
  return t('pages.monitor.server.durationMinutesSeconds', {
    minutes,
    seconds: seconds % 60,
  });
}

const statusMeta: Record<string, { color?: string; key: string }> = {
  Degraded: { color: 'orange', key: 'pages.monitor.server.statusDegraded' },
  Healthy: { color: 'green', key: 'pages.monitor.server.statusHealthy' },
  Timeout: { color: 'red', key: 'pages.monitor.server.statusTimeout' },
  Unhealthy: { color: 'red', key: 'pages.monitor.server.statusUnhealthy' },
  Unknown: { color: 'orange', key: 'pages.monitor.server.statusUnknown' },
};

function statusOf(status?: string) {
  const meta = statusMeta[status ?? ''];
  return meta
    ? { color: meta.color, text: t(meta.key) }
    : { text: status ?? t('pages.monitor.server.statusUnknown') };
}

function usageColor(percent: number) {
  if (percent >= 90) {
    return '#f5222d';
  }
  if (percent >= 75) {
    return '#fa8c16';
  }
  return brandTokens.success;
}
</script>

<template>
  <Page>
    <div class="flex flex-col gap-3">
      <Alert
        v-if="hasDegradation"
        type="warning"
        show-icon
        :message="$t('pages.monitor.server.degradedTitle')"
        :description="
          errorMessage || $t('pages.monitor.server.degradedDescription')
        "
      />

      <div
        class="bg-card flex flex-wrap items-center justify-between gap-2 rounded-lg px-4 py-2"
      >
        <div class="text-[15px] font-medium">
          {{ $t('pages.monitor.server.title') }}
        </div>
        <div class="flex items-center gap-3 text-sm text-gray-500">
          <span>
            {{
              $t('pages.monitor.server.lastRefresh', {
                time: lastLoadedAt ?? '-',
              })
            }}
          </span>
          <span>
            {{
              $t('pages.monitor.server.refreshInterval', {
                seconds: refreshSeconds,
              })
            }}
          </span>
          <Button size="small" :loading="loading" @click="loadInfo">
            {{ $t('pages.common.refresh') }}
          </Button>
        </div>
      </div>

      <div class="grid grid-cols-1 gap-3 xl:grid-cols-2">
        <Card size="small" :title="$t('pages.monitor.server.runtimeSection')">
          <Descriptions :column="2" size="small" :items="runtimeItems" />
        </Card>
        <Card size="small" :title="$t('pages.monitor.server.cpuSection')">
          <Descriptions :column="2" size="small" :items="cpuItems" />
        </Card>
        <Card size="small" :title="$t('pages.monitor.server.processSection')">
          <Descriptions :column="2" size="small" :items="processItems" />
        </Card>
        <Card size="small" :title="$t('pages.monitor.server.diskSection')">
          <Table
            :columns="diskColumns"
            :data-source="info?.disks ?? []"
            :loading="loading"
            :pagination="false"
            row-key="name"
            size="small"
          />
        </Card>
      </div>

      <Card
        size="small"
        :title="$t('pages.monitor.server.dependenciesSection')"
      >
        <Table
          :columns="dependencyColumns"
          :data-source="info?.dependencies ?? []"
          :loading="loading"
          :pagination="false"
          row-key="name"
          size="small"
        />
      </Card>
    </div>
  </Page>
</template>
