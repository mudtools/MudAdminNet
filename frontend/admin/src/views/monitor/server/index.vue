<script setup lang="ts">
import type { ServerInfo } from '@/api/monitor/server/model';
import type { DescriptionsProps, TableProps } from 'antdv-next';

import { computed, h, onBeforeUnmount, onMounted, ref, watch } from 'vue';

import { serverInfo } from '@/api/monitor/server';
import { Page } from '@/components';
import { brandTokens } from '@mud/styles/theme';
import { useDocumentVisibility, useIntervalFn } from '@vueuse/core';
import { Alert, Button, Card, Descriptions, Table, Tag } from 'antdv-next';
import dayjs from 'dayjs';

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
    { label: '主机名', content: runtime.machineName ?? '-' },
    { label: '运行时', content: runtime.frameworkDescription ?? '-' },
    { label: '操作系统', content: runtime.osDescription ?? '-' },
    { label: '架构', content: runtime.osArchitecture ?? '-' },
    { label: '进程架构', content: runtime.processArchitecture ?? '-' },
    { label: '时区', content: runtime.timeZone ?? '-' },
    { label: '已运行', content: formatDuration(runtime.uptimeSeconds) },
  ];
});

const processItems = computed<DescriptionsProps['items']>(() => {
  const process = info.value?.process;
  if (!process) {
    return [];
  }
  return [
    { label: '工作集', content: formatBytes(process.workingSetBytes) },
    { label: '私有内存', content: formatBytes(process.privateMemoryBytes) },
    { label: '托管堆', content: formatBytes(process.managedHeapBytes) },
    { label: '线程数', content: process.threadCount },
    { label: '句柄数', content: process.handleCount },
  ];
});

const cpuItems = computed<DescriptionsProps['items']>(() => {
  const cpu = info.value?.cpu;
  if (!cpu) {
    return [];
  }
  return [
    { label: '逻辑核心', content: cpu.processorCount },
    { label: '平均使用率', content: `${cpu.averageUsagePercent.toFixed(1)}%` },
    {
      label: '累计 CPU 时间',
      content: `${cpu.totalProcessorTimeSeconds.toFixed(1)}s`,
    },
  ];
});

const diskColumns: TableProps['columns'] = [
  { dataIndex: 'name', title: '挂载点', width: 160 },
  { dataIndex: 'driveType', title: '类型', width: 100 },
  { dataIndex: 'format', title: '格式', width: 100 },
  {
    dataIndex: 'totalBytes',
    title: '总容量',
    width: 110,
    render: (value: number) => formatBytes(value),
  },
  {
    dataIndex: 'freeBytes',
    title: '可用',
    width: 110,
    render: (value: number) => formatBytes(value),
  },
  {
    dataIndex: 'usedPercent',
    title: '使用率',
    width: 100,
    render: (value: number) =>
      h(
        'span',
        { style: { color: usageColor(value) } },
        `${value.toFixed(1)}%`,
      ),
  },
];

const dependencyColumns: TableProps['columns'] = [
  { dataIndex: 'name', title: '依赖', width: 160 },
  {
    dataIndex: 'status',
    title: '状态',
    width: 100,
    render: (value: string) => {
      const meta = statusOf(value);
      return h(Tag, { color: meta.color }, () => meta.text);
    },
  },
  { dataIndex: 'description', title: '说明', ellipsis: true },
  {
    dataIndex: 'durationMs',
    title: '耗时',
    width: 90,
    render: (value: number) => `${value} ms`,
  },
];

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
    errorMessage.value = '服务监控数据加载失败，页面展示可能不是最新状态';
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
    return `${days} 天 ${hours} 小时`;
  }
  if (hours > 0) {
    return `${hours} 小时 ${minutes} 分`;
  }
  return `${minutes} 分 ${seconds % 60} 秒`;
}

const statusMeta: Record<string, { color?: string; text: string }> = {
  Degraded: { color: 'orange', text: '降级' },
  Healthy: { color: 'green', text: '正常' },
  Timeout: { color: 'red', text: '超时' },
  Unhealthy: { color: 'red', text: '异常' },
  Unknown: { color: 'orange', text: '未知' },
};

function statusOf(status?: string) {
  return statusMeta[status ?? ''] ?? { text: status ?? '未知' };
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
        message="部分依赖状态异常"
        :description="
          errorMessage ||
          '依赖健康检查存在非正常项，请结合服务端日志排查；页面仍会按周期刷新。'
        "
      />

      <div
        class="bg-card flex flex-wrap items-center justify-between gap-2 rounded-lg px-4 py-2"
      >
        <div class="text-[15px] font-medium">服务监控</div>
        <div class="flex items-center gap-3 text-sm text-gray-500">
          <span>最后刷新：{{ lastLoadedAt ?? '-' }}</span>
          <span>刷新周期：{{ refreshSeconds }}s</span>
          <Button size="small" :loading="loading" @click="loadInfo"
            >刷新</Button
          >
        </div>
      </div>

      <div class="grid grid-cols-1 gap-3 xl:grid-cols-2">
        <Card size="small" title="运行时">
          <Descriptions :column="2" size="small" :items="runtimeItems" />
        </Card>
        <Card size="small" title="CPU">
          <Descriptions :column="2" size="small" :items="cpuItems" />
        </Card>
        <Card size="small" title="进程">
          <Descriptions :column="2" size="small" :items="processItems" />
        </Card>
        <Card size="small" title="磁盘">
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

      <Card size="small" title="依赖健康">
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
