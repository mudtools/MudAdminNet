<script setup lang="ts">
import type { WorkflowMonitorOverview } from '@/api/workflow/monitor/model';
import type { EChartsOption } from 'echarts';

import {
  computed,
  h,
  onActivated,
  onBeforeUnmount,
  onDeactivated,
  onMounted,
  ref,
  watch,
} from 'vue';

import { workflowMonitorOverview } from '@/api/workflow/monitor';
import { Page } from '@/components';
import { getDictOptions } from '@/utils/dict';
import { ReloadOutlined } from '@antdv-next/icons';
import { DictEnum } from '@mud/foundation';
import { brandTokens } from '@mud/styles/theme';
import { useI18n } from '@mud/ui/locales';
import { useDocumentVisibility, useIntervalFn } from '@vueuse/core';
import { Alert, Button, Card, Segmented, Spin } from 'antdv-next';
import dayjs from 'dayjs';

import BaseChart from './components/base-chart.vue';

defineOptions({ name: 'WorkflowMonitor' });

const { t } = useI18n() as unknown as {
  t: (key: string, args?: Record<string, unknown>) => string;
};

/** 自动刷新间隔，与系统监控页保持一致的盯守节奏 */
const refreshSeconds = 30;

const loading = ref(false);
const loadError = ref('');
const trendDays = ref(14);
const overview = ref<WorkflowMonitorOverview>();
let loadRequestSeq = 0;
const visibility = useDocumentVisibility();
const { pause, resume } = useIntervalFn(
  () => {
    void load();
  },
  refreshSeconds * 1000,
  { immediate: false },
);
// 首挂时 onMounted 与 onActivated 会连续触发，首激活只保留 onMounted 的请求
let activatedOnce = false;

const statCards = computed(() => {
  const data = overview.value;
  return [
    {
      title: t('pages.workflow.monitor.activeInstances'),
      value: data ? String(data.activeInstances) : '-',
      desc: data
        ? t('pages.workflow.monitor.activeInstancesDesc', {
            count: data.totalInstances,
          })
        : t('pages.workflow.monitor.last30'),
    },
    {
      title: t('pages.workflow.monitor.finishedInstances'),
      value: data ? String(data.finishedInstances) : '-',
      desc: t('pages.workflow.monitor.finishedInstancesDesc'),
    },
    {
      title: t('pages.workflow.monitor.pendingTasks'),
      value: data ? String(data.pendingTasks) : '-',
      desc: t('pages.workflow.monitor.pendingTasksDesc'),
    },
    {
      title: t('pages.workflow.monitor.dueEventWaits'),
      value: data ? String(data.dueEventWaits) : '-',
      desc: t('pages.workflow.monitor.dueEventWaitsDesc'),
    },
    {
      title: t('pages.workflow.monitor.todayStarted'),
      value: data ? String(data.todayStarted) : '-',
      desc: t('pages.workflow.monitor.todayStartedDesc'),
    },
    {
      title: t('pages.workflow.monitor.todayFinished'),
      value: data ? String(data.todayFinished) : '-',
      desc: t('pages.workflow.monitor.todayFinishedDesc'),
    },
    {
      title: t('pages.workflow.monitor.avgDuration'),
      value: data ? formatDuration(data.avgDurationMinutes) : '-',
      desc: t('pages.workflow.monitor.avgDurationDesc'),
    },
    {
      title: t('pages.workflow.monitor.autoPassRate'),
      value: data ? `${(data.autoPassRate * 100).toFixed(1)}%` : '-',
      desc: t('pages.workflow.monitor.autoPassRateDesc'),
    },
  ];
});

const trendOption = computed<EChartsOption>(() => {
  const trend = overview.value?.dailyTrend ?? [];
  return {
    color: [brandTokens.primary, brandTokens.success],
    grid: { top: 40, left: 10, right: 20, bottom: 10, containLabel: true },
    legend: {
      data: [
        t('pages.workflow.monitor.started'),
        t('pages.workflow.monitor.finished'),
      ],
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
        name: t('pages.workflow.monitor.started'),
        type: 'line',
        smooth: true,
        showSymbol: false,
        data: trend.map((item) => item.started),
        lineStyle: { width: 3 },
        areaStyle: { opacity: 0.12 },
      },
      {
        name: t('pages.workflow.monitor.finished'),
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
  const statusLabels = new Map(
    getDictOptions(DictEnum.WF_BUSINESS_STATUS).map((item) => [
      item.value,
      item.label,
    ]),
  );
  return {
    color: brandTokens.statusPalette,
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
        name: t('pages.workflow.monitor.instanceStatus'),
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
        data: items.map((item) => ({
          name: statusLabels.get(item.status) ?? item.label,
          value: item.count,
        })),
      },
    ],
  };
});

const hasStatus = computed(() =>
  (overview.value?.statusDistribution ?? []).some((item) => item.count > 0),
);

function formatDuration(minutes: number) {
  if (!minutes || minutes <= 0) {
    return t('pages.workflow.monitor.durationZero');
  }
  if (minutes < 60) {
    return t('pages.workflow.monitor.durationMinutes', {
      value: minutes.toFixed(0),
    });
  }
  const hours = minutes / 60;
  if (hours < 24) {
    return t('pages.workflow.monitor.durationHours', {
      value: hours.toFixed(1),
    });
  }
  return t('pages.workflow.monitor.durationDays', {
    value: (hours / 24).toFixed(1),
  });
}

async function load() {
  const current = ++loadRequestSeq;
  const days = trendDays.value;
  loading.value = true;
  try {
    const result = await workflowMonitorOverview({ trendDays: days });
    if (current === loadRequestSeq) {
      overview.value = result;
      loadError.value = '';
    }
  } catch (error) {
    // 刷新失败保留上一次快照与自动刷新计时，仅提示错误
    if (current === loadRequestSeq) {
      loadError.value =
        error instanceof Error
          ? error.message
          : t('pages.workflow.monitor.loadFailed');
    }
  } finally {
    if (current === loadRequestSeq) {
      loading.value = false;
    }
  }
}

function handleManualRefresh() {
  void load();
  if (visibility.value === 'visible') {
    pause();
    resume();
  }
}

function handleTrendDaysChange(value: number | string) {
  trendDays.value = Number(value);
  void load();
}

watch(visibility, (value) => {
  if (value === 'visible') {
    resume();
    void load();
  } else {
    pause();
  }
});

onMounted(() => {
  void load();
  if (visibility.value === 'visible') {
    resume();
  }
});

onActivated(() => {
  if (!activatedOnce) {
    activatedOnce = true;
    return;
  }
  void load();
  if (visibility.value === 'visible') {
    resume();
  }
});

onDeactivated(() => pause());

onBeforeUnmount(() => {
  pause();
  ++loadRequestSeq;
});
</script>

<template>
  <Page content-class="p-4 lg:p-6">
    <Spin :spinning="loading" size="large" :delay="200">
      <div class="flex flex-col gap-4 lg:gap-6">
        <div class="flex flex-wrap items-center justify-between gap-3">
          <div>
            <div class="text-lg font-medium">
              {{ $t('pages.workflow.monitor.title') }}
            </div>
            <div class="text-muted-foreground text-xs">
              {{
                overview
                  ? $t('pages.workflow.monitor.generatedAt', {
                      time: dayjs(overview.generatedAt).format(
                        'YYYY-MM-DD HH:mm:ss',
                      ),
                    })
                  : $t('pages.workflow.monitor.loading')
              }}
              ·
              {{
                $t('pages.workflow.monitor.refreshInterval', {
                  seconds: refreshSeconds,
                })
              }}
            </div>
          </div>
          <div class="flex items-center gap-3">
            <Segmented
              :value="trendDays"
              :options="[
                { label: $t('pages.workflow.monitor.range7'), value: 7 },
                { label: $t('pages.workflow.monitor.range14'), value: 14 },
                { label: $t('pages.workflow.monitor.range30'), value: 30 },
              ]"
              @change="handleTrendDaysChange"
            />
            <Button :icon="h(ReloadOutlined)" @click="handleManualRefresh">
              {{ $t('pages.common.refresh') }}
            </Button>
          </div>
        </div>

        <Alert v-if="loadError" type="error" show-icon :message="loadError" />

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
                <span>{{ $t('pages.workflow.monitor.trendTitle') }}</span>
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
                <span>{{
                  $t('pages.workflow.monitor.statusDistribution')
                }}</span>
              </div>
            </template>
            <BaseChart v-if="hasStatus" :option="statusOption" height="320px" />
            <div
              v-else
              class="text-muted-foreground flex h-[320px] items-center justify-center text-sm"
            >
              {{ $t('pages.workflow.monitor.empty') }}
            </div>
          </Card>
        </div>
      </div>
    </Spin>
  </Page>
</template>
