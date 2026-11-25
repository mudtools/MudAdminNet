<script setup lang="ts">
import type { WorkflowMonitorOverview } from '@/api/workflow/monitor/model';
import type { EChartsOption } from 'echarts';

import { computed, h, onBeforeUnmount, onMounted, ref } from 'vue';

import { workflowMonitorOverview } from '@/api/workflow/monitor';
import { Page } from '@/components';
import { ReloadOutlined } from '@antdv-next/icons';
import { Button, Card, Segmented, Spin } from 'antdv-next';
import dayjs from 'dayjs';

import BaseChart from './components/base-chart.vue';

defineOptions({ name: 'WorkflowMonitor' });

const loading = ref(false);
const trendDays = ref(14);
const overview = ref<WorkflowMonitorOverview>();
let loadRequestSeq = 0;

const statCards = computed(() => {
  const data = overview.value;
  return [
    {
      title: '进行中实例',
      value: data ? String(data.activeInstances) : '-',
      desc: data ? `近 30 天共 ${data.totalInstances} 个` : '近 30 天',
    },
    {
      title: '已结束实例',
      value: data ? String(data.finishedInstances) : '-',
      desc: '完成 / 作废 / 终止',
    },
    {
      title: '待办任务',
      value: data ? String(data.pendingTasks) : '-',
      desc: '当前积压',
    },
    {
      title: '到期事件等待',
      value: data ? String(data.dueEventWaits) : '-',
      desc: '需尽快处理',
    },
    {
      title: '今日发起',
      value: data ? String(data.todayStarted) : '-',
      desc: '今日新增实例',
    },
    {
      title: '今日结束',
      value: data ? String(data.todayFinished) : '-',
      desc: '今日完成实例',
    },
    {
      title: '平均耗时',
      value: data ? formatDuration(data.avgDurationMinutes) : '-',
      desc: '近 30 天已完成',
    },
    {
      title: '自动通过率',
      value: data ? `${(data.autoPassRate * 100).toFixed(1)}%` : '-',
      desc: '近 30 天自动跳过占比',
    },
  ];
});

const trendOption = computed<EChartsOption>(() => {
  const trend = overview.value?.dailyTrend ?? [];
  return {
    color: ['#1677ff', '#52c41a'],
    grid: { top: 40, left: 10, right: 20, bottom: 10, containLabel: true },
    legend: {
      data: ['发起数', '结束数'],
      top: 0,
      right: 0,
      icon: 'roundRect',
      itemWidth: 12,
      itemHeight: 4,
    },
    tooltip: { trigger: 'axis' },
    xAxis: {
      type: 'category',
      boundaryGap: false,
      data: trend.map((item) => item.date.slice(5)),
      axisLine: { lineStyle: { color: '#e8e8e8' } },
      axisLabel: { color: '#999' },
    },
    yAxis: {
      type: 'value',
      minInterval: 1,
      splitLine: { lineStyle: { color: '#f0f0f0', type: 'dashed' } },
      axisLabel: { color: '#999' },
    },
    series: [
      {
        name: '发起数',
        type: 'line',
        smooth: true,
        showSymbol: false,
        data: trend.map((item) => item.started),
        lineStyle: { width: 3 },
        areaStyle: { opacity: 0.12 },
      },
      {
        name: '结束数',
        type: 'line',
        smooth: true,
        showSymbol: false,
        data: trend.map((item) => item.finished),
        lineStyle: { width: 3 },
        areaStyle: { opacity: 0.12 },
      },
    ],
  };
});

const statusOption = computed<EChartsOption>(() => {
  const items = (overview.value?.statusDistribution ?? []).filter(
    (item) => item.count > 0,
  );
  return {
    color: [
      '#1677ff',
      '#faad14',
      '#ff4d4f',
      '#722ed1',
      '#52c41a',
      '#13c2c2',
      '#8c8c8c',
    ],
    tooltip: { trigger: 'item', formatter: '{b}: {c} ({d}%)' },
    legend: {
      orient: 'vertical',
      right: 10,
      top: 'center',
      icon: 'circle',
      itemWidth: 8,
      itemHeight: 8,
    },
    series: [
      {
        name: '实例状态',
        type: 'pie',
        radius: ['45%', '70%'],
        center: ['38%', '50%'],
        avoidLabelOverlap: false,
        itemStyle: { borderRadius: 6, borderWidth: 2 },
        label: { show: false },
        emphasis: {
          label: { show: true, fontSize: 16, fontWeight: 'bold' },
        },
        labelLine: { show: false },
        data: items.map((item) => ({ name: item.label, value: item.count })),
      },
    ],
  };
});

const hasStatus = computed(() =>
  (overview.value?.statusDistribution ?? []).some((item) => item.count > 0),
);

function formatDuration(minutes: number) {
  if (!minutes || minutes <= 0) {
    return '0 分钟';
  }
  if (minutes < 60) {
    return `${minutes.toFixed(0)} 分钟`;
  }
  const hours = minutes / 60;
  if (hours < 24) {
    return `${hours.toFixed(1)} 小时`;
  }
  return `${(hours / 24).toFixed(1)} 天`;
}

async function load() {
  const current = ++loadRequestSeq;
  const days = trendDays.value;
  loading.value = true;
  try {
    const result = await workflowMonitorOverview({ trendDays: days });
    if (current === loadRequestSeq) {
      overview.value = result;
    }
  } finally {
    if (current === loadRequestSeq) {
      loading.value = false;
    }
  }
}

function handleTrendDaysChange(value: number | string) {
  trendDays.value = Number(value);
  void load();
}

onMounted(load);
onBeforeUnmount(() => {
  ++loadRequestSeq;
});
</script>

<template>
  <Page content-class="p-4 lg:p-6">
    <Spin :spinning="loading" size="large" :delay="200">
      <div class="flex flex-col gap-4 lg:gap-6">
        <div class="flex flex-wrap items-center justify-between gap-3">
          <div>
            <div class="text-lg font-medium">流程监控</div>
            <div class="text-muted-foreground text-xs">
              {{
                overview
                  ? `统计时间 ${dayjs(overview.generatedAt).format('YYYY-MM-DD HH:mm:ss')}`
                  : '加载中…'
              }}
            </div>
          </div>
          <div class="flex items-center gap-3">
            <Segmented
              :value="trendDays"
              :options="[
                { label: '近 7 天', value: 7 },
                { label: '近 14 天', value: 14 },
                { label: '近 30 天', value: 30 },
              ]"
              @change="handleTrendDaysChange"
            />
            <Button :icon="h(ReloadOutlined)" @click="load">刷新</Button>
          </div>
        </div>

        <div class="grid grid-cols-1 gap-4 sm:grid-cols-2 xl:grid-cols-4">
          <div v-for="item in statCards" :key="item.title" class="card-box p-5">
            <p class="text-muted-foreground mb-2 text-sm">{{ item.title }}</p>
            <p class="text-2xl font-bold tabular-nums">{{ item.value }}</p>
            <p class="text-muted-foreground mt-2 text-xs">{{ item.desc }}</p>
          </div>
        </div>

        <div class="grid grid-cols-1 gap-4 lg:gap-6 xl:grid-cols-3">
          <Card class="xl:col-span-2" :body-style="{ padding: '20px' }">
            <template #title>
              <div class="flex items-center gap-2">
                <span
                  class="icon-[lucide--activity] text-primary size-[18px]"
                ></span>
                <span>发起 / 结束趋势</span>
              </div>
            </template>
            <BaseChart :option="trendOption" height="320px" />
          </Card>
          <Card :body-style="{ padding: '20px' }">
            <template #title>
              <div class="flex items-center gap-2">
                <span
                  class="icon-[lucide--pie-chart] text-primary size-[18px]"
                ></span>
                <span>状态分布</span>
              </div>
            </template>
            <BaseChart v-if="hasStatus" :option="statusOption" height="320px" />
            <div
              v-else
              class="text-muted-foreground flex h-[320px] items-center justify-center text-sm"
            >
              近 30 天暂无实例
            </div>
          </Card>
        </div>
      </div>
    </Spin>
  </Page>
</template>
