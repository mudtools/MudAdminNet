<script setup lang="ts">
import type { EChartsOption } from 'echarts';

import { computed, ref } from 'vue';

import { Page } from '@/components';
import { TinyColor } from '@ctrl/tinycolor';
import { brandTokens } from '@mud/styles/theme';
import { StatCard } from '@mud/ui/business';
import { useI18n } from '@mud/ui/locales';
import { Card, Segmented } from 'antdv-next';

import BaseChart from './components/base-chart.vue';

defineOptions({ name: 'DashboardAnalytics' });

const { locale, t } = useI18n() as unknown as {
  locale: { value: string };
  t: (key: string, params?: Record<string, number | string>) => string;
};

function withOpacity(color: string, opacity: number) {
  return new TinyColor(color).setAlpha(opacity).toRgbString();
}

/* ==================== 顶部统计卡片 (mock 数据) ==================== */
const statCards = computed(() => [
  {
    title: t('pages.dashboard.analytics.statCards.totalVisits'),
    value: 89_254,
    trend: 12.5,
    desc: t('pages.dashboard.analytics.statCards.vsLastMonth'),
    color: 'primary' as const,
    icon: 'icon-[lucide--eye]',
    prefix: '',
    suffix: '',
  },
  {
    title: t('pages.dashboard.analytics.statCards.activeUsers'),
    value: 18_932,
    trend: 8.2,
    desc: t('pages.dashboard.analytics.statCards.vsLastWeek'),
    color: 'success' as const,
    icon: 'icon-[lucide--users]',
    prefix: '',
    suffix: '',
  },
  {
    title: t('pages.dashboard.analytics.statCards.totalOrders'),
    value: 4567,
    trend: -3.1,
    desc: t('pages.dashboard.analytics.statCards.vsYesterday'),
    color: 'warning' as const,
    icon: 'icon-[lucide--shopping-cart]',
    prefix: '',
    suffix: ` ${t('pages.dashboard.analytics.statCards.orderUnit')}`,
  },
  {
    title: t('pages.dashboard.analytics.statCards.totalRevenue'),
    value: 928_540,
    trend: 15.7,
    desc: t('pages.dashboard.analytics.statCards.vsLastMonth'),
    color: 'destructive' as const,
    icon: 'icon-[lucide--wallet]',
    prefix: '¥',
    suffix: '',
  },
]);

/* ==================== 访问趋势 (mock 数据) ==================== */
const trendRange = ref<'month' | 'week'>('week');

const weekdayLabels = computed(() => [
  t('pages.dashboard.analytics.weekdays.monday'),
  t('pages.dashboard.analytics.weekdays.tuesday'),
  t('pages.dashboard.analytics.weekdays.wednesday'),
  t('pages.dashboard.analytics.weekdays.thursday'),
  t('pages.dashboard.analytics.weekdays.friday'),
  t('pages.dashboard.analytics.weekdays.saturday'),
  t('pages.dashboard.analytics.weekdays.sunday'),
]);

function buildTrendOption(range: 'month' | 'week'): EChartsOption {
  const xData =
    range === 'week'
      ? weekdayLabels.value
      : Array.from({ length: 30 }, (_, i) =>
          t('pages.dashboard.analytics.trend.dayLabel', { day: i + 1 }),
        );
  const visitData =
    range === 'week'
      ? [820, 932, 901, 934, 1290, 1330, 1320]
      : Array.from({ length: 30 }, () => 600 + Math.floor(Math.random() * 900));
  const orderData =
    range === 'week'
      ? [320, 432, 401, 534, 690, 730, 620]
      : Array.from({ length: 30 }, () => 200 + Math.floor(Math.random() * 500));

  return {
    color: [brandTokens.primary, brandTokens.success],
    grid: { top: 40, left: 10, right: 20, bottom: 10, containLabel: true },
    legend: {
      data: [
        t('pages.dashboard.analytics.trend.visits'),
        t('pages.dashboard.analytics.trend.orders'),
      ],
      top: 0,
      right: 0,
      icon: 'roundRect',
      itemWidth: 12,
      itemHeight: 4,
    },
    series: [
      {
        name: t('pages.dashboard.analytics.trend.visits'),
        type: 'line',
        smooth: true,
        showSymbol: false,
        data: visitData,
        lineStyle: { width: 3 },
        areaStyle: {
          opacity: 0.15,
          color: {
            type: 'linear',
            x: 0,
            y: 0,
            x2: 0,
            y2: 1,
            colorStops: [
              { offset: 0, color: brandTokens.primary },
              { offset: 1, color: withOpacity(brandTokens.primary, 0.01) },
            ],
          },
        },
      },
      {
        name: t('pages.dashboard.analytics.trend.orders'),
        type: 'line',
        smooth: true,
        showSymbol: false,
        data: orderData,
        lineStyle: { width: 3 },
        areaStyle: {
          opacity: 0.15,
          color: {
            type: 'linear',
            x: 0,
            y: 0,
            x2: 0,
            y2: 1,
            colorStops: [
              { offset: 0, color: brandTokens.success },
              { offset: 1, color: withOpacity(brandTokens.success, 0.01) },
            ],
          },
        },
      },
    ],
    tooltip: {
      trigger: 'axis',
      backgroundColor: 'rgba(255,255,255,0.95)',
      borderColor: '#eee',
      borderWidth: 1,
      textStyle: { color: '#333' },
      axisPointer: { type: 'cross', crossStyle: { color: '#999' } },
    },
    xAxis: {
      type: 'category',
      boundaryGap: false,
      data: xData,
      axisLine: { lineStyle: { color: '#e8e8e8' } },
      axisLabel: { color: '#999' },
    },
    yAxis: {
      type: 'value',
      splitLine: { lineStyle: { color: '#f0f0f0', type: 'dashed' } },
      axisLabel: { color: '#999' },
    },
  };
}

function onTrendRangeChange(val: number | string) {
  trendRange.value = val as 'month' | 'week';
}

const trendOption = computed<EChartsOption>(() => {
  // 依赖 locale，切换语言时重建图表配置
  locale.value;
  return buildTrendOption(trendRange.value);
});

/* ==================== 流量来源 (mock 数据) ==================== */
const sourceOption = computed<EChartsOption>(() => ({
  color: brandTokens.chartPalette.slice(0, 5),
  legend: {
    orient: 'vertical',
    right: 10,
    top: 'center',
    icon: 'circle',
    itemHeight: 8,
    itemWidth: 8,
    textStyle: { color: '#666' },
  },
  series: [
    {
      name: t('pages.dashboard.analytics.source.seriesName'),
      type: 'pie',
      radius: ['45%', '70%'],
      center: ['38%', '50%'],
      avoidLabelOverlap: false,
      itemStyle: { borderRadius: 6, borderColor: '#fff', borderWidth: 2 },
      label: { show: false },
      emphasis: {
        label: {
          show: true,
          fontSize: 16,
          fontWeight: 'bold',
          formatter: '{b}\n{d}%',
        },
      },
      labelLine: { show: false },
      data: [
        {
          value: 1048,
          name: t('pages.dashboard.analytics.source.searchEngine'),
        },
        { value: 735, name: t('pages.dashboard.analytics.source.direct') },
        { value: 580, name: t('pages.dashboard.analytics.source.email') },
        { value: 484, name: t('pages.dashboard.analytics.source.affiliate') },
        { value: 300, name: t('pages.dashboard.analytics.source.video') },
      ],
    },
  ],
  tooltip: { trigger: 'item', formatter: '{a} <br/>{b}: {c} ({d}%)' },
}));

/* ==================== 周活跃度 (mock 数据) ==================== */
const activityOption = computed<EChartsOption>(() => ({
  color: [brandTokens.primary],
  grid: { top: 30, left: 10, right: 10, bottom: 10, containLabel: true },
  series: [
    {
      name: t('pages.dashboard.analytics.activity.seriesName'),
      type: 'bar',
      barWidth: '45%',
      data: [320, 432, 501, 634, 790, 930, 820],
      itemStyle: {
        borderRadius: [6, 6, 0, 0],
        color: {
          type: 'linear',
          x: 0,
          y: 0,
          x2: 0,
          y2: 1,
          colorStops: [
            { offset: 0, color: brandTokens.primaryHover },
            { offset: 1, color: brandTokens.primary },
          ],
        },
      },
    },
  ],
  tooltip: { trigger: 'axis', axisPointer: { type: 'shadow' } },
  xAxis: {
    type: 'category',
    data: weekdayLabels.value,
    axisLine: { lineStyle: { color: '#e8e8e8' } },
    axisLabel: { color: '#999' },
  },
  yAxis: {
    type: 'value',
    splitLine: { lineStyle: { color: '#f0f0f0', type: 'dashed' } },
    axisLabel: { color: '#999' },
  },
}));

/* ==================== 项目进度 (mock 数据) ==================== */
const taskList = computed(() => [
  {
    name: t('pages.dashboard.analytics.project.userModule'),
    percent: 86,
    color: 'bg-primary',
  },
  {
    name: t('pages.dashboard.analytics.project.orderRefactor'),
    percent: 64,
    color: 'bg-success',
  },
  {
    name: t('pages.dashboard.analytics.project.dataScreen'),
    percent: 42,
    color: 'bg-warning',
  },
  {
    name: t('pages.dashboard.analytics.project.permissionUpgrade'),
    percent: 28,
    color: 'bg-destructive',
  },
]);

/* ==================== 待办事项 (mock 数据) ==================== */
const todoList = computed(() => [
  {
    title: t('pages.dashboard.analytics.todo.dashboardRefactor'),
    tag: t('pages.dashboard.analytics.todo.tags.inProgress'),
    tagColor: 'bg-primary/10 text-primary',
    icon: 'icon-[lucide--layout-dashboard]',
  },
  {
    title: t('pages.dashboard.analytics.todo.captchaRefresh'),
    tag: t('pages.dashboard.analytics.todo.tags.urgent'),
    tagColor: 'bg-destructive/10 text-destructive',
    icon: 'icon-[lucide--bug]',
  },
  {
    title: t('pages.dashboard.analytics.todo.componentDocs'),
    tag: t('pages.dashboard.analytics.todo.tags.todo'),
    tagColor: 'bg-warning/10 text-warning',
    icon: 'icon-[lucide--file-text]',
  },
  {
    title: t('pages.dashboard.analytics.todo.tablePerf'),
    tag: t('pages.dashboard.analytics.todo.tags.optimize'),
    tagColor: 'bg-success/10 text-success',
    icon: 'icon-[lucide--gauge]',
  },
]);
</script>

<template>
  <Page content-class="p-4 lg:p-6">
    <div class="enter-y flex flex-col gap-4 lg:gap-6">
      <!-- 顶部统计卡片 -->
      <div class="grid grid-cols-1 gap-4 sm:grid-cols-2 xl:grid-cols-4">
        <StatCard
          v-for="(item, index) in statCards"
          :key="index"
          :color="item.color"
          :desc="item.desc"
          :icon="item.icon"
          :prefix="item.prefix"
          :suffix="item.suffix"
          :title="item.title"
          :trend="item.trend"
          :value="item.value"
        />
      </div>

      <!-- 图表区域 -->
      <div class="grid grid-cols-1 gap-4 lg:gap-6 xl:grid-cols-3">
        <Card class="xl:col-span-2" :styles="{ body: { padding: '20px' } }">
          <template #title>
            <div class="flex items-center gap-2">
              <span
                class="icon-[lucide--activity] text-primary size-[18px]"
              ></span>
              <span>{{ $t('pages.dashboard.analytics.trend.cardTitle') }}</span>
            </div>
          </template>
          <template #extra>
            <Segmented
              v-model:value="trendRange"
              :options="[
                {
                  label: $t('pages.dashboard.analytics.trend.thisWeek'),
                  value: 'week',
                },
                {
                  label: $t('pages.dashboard.analytics.trend.thisMonth'),
                  value: 'month',
                },
              ]"
              size="small"
              @change="onTrendRangeChange"
            />
          </template>
          <BaseChart :option="trendOption" height="320px" />
        </Card>

        <Card :styles="{ body: { padding: '20px' } }">
          <template #title>
            <div class="flex items-center gap-2">
              <span
                class="icon-[lucide--pie-chart] text-success size-[18px]"
              ></span>
              <span>{{
                $t('pages.dashboard.analytics.source.cardTitle')
              }}</span>
            </div>
          </template>
          <BaseChart :option="sourceOption" height="320px" />
        </Card>
      </div>

      <!-- 第二行图表 -->
      <div class="grid grid-cols-1 gap-4 lg:gap-6 xl:grid-cols-3">
        <Card class="xl:col-span-2" :styles="{ body: { padding: '20px' } }">
          <template #title>
            <div class="flex items-center gap-2">
              <span
                class="icon-[lucide--bar-chart-3] text-warning size-[18px]"
              ></span>
              <span>{{
                $t('pages.dashboard.analytics.activity.cardTitle')
              }}</span>
            </div>
          </template>
          <BaseChart :option="activityOption" height="300px" />
        </Card>

        <Card :styles="{ body: { padding: '20px' } }">
          <template #title>
            <div class="flex items-center gap-2">
              <span
                class="icon-[lucide--rocket] text-destructive size-[18px]"
              ></span>
              <span>{{
                $t('pages.dashboard.analytics.project.cardTitle')
              }}</span>
            </div>
          </template>
          <div class="flex flex-col gap-5 py-2">
            <div
              v-for="(task, index) in taskList"
              :key="index"
              class="flex flex-col gap-2"
            >
              <div class="flex items-center justify-between text-sm">
                <span class="text-foreground font-medium">{{ task.name }}</span>
                <span class="text-muted-foreground tabular-nums">
                  {{ task.percent }}%
                </span>
              </div>
              <div class="bg-muted h-2 w-full overflow-hidden rounded-full">
                <div
                  class="h-full rounded-full transition-all duration-700"
                  :class="task.color"
                  :style="{ width: `${task.percent}%` }"
                ></div>
              </div>
            </div>
          </div>
        </Card>
      </div>

      <!-- 待办事项 -->
      <Card :styles="{ body: { padding: '20px' } }">
        <template #title>
          <div class="flex items-center gap-2">
            <span
              class="icon-[lucide--list-checks] text-primary size-[18px]"
            ></span>
            <span>{{ $t('pages.dashboard.analytics.todo.cardTitle') }}</span>
          </div>
        </template>
        <template #extra>
          <span class="text-muted-foreground text-xs">
            {{
              $t('pages.dashboard.analytics.todo.total', {
                count: todoList.length,
              })
            }}
          </span>
        </template>
        <div class="grid grid-cols-1 gap-3 sm:grid-cols-2 xl:grid-cols-4">
          <div
            v-for="(todo, index) in todoList"
            :key="index"
            class="card-box hover:shadow-float flex items-center gap-3 p-4 transition-all duration-300 hover:-translate-y-0.5"
          >
            <div class="bg-muted flex-center size-10 shrink-0 rounded-lg">
              <span class="size-5" :class="todo.icon"></span>
            </div>
            <div class="min-w-0 flex-1">
              <p class="truncate text-sm font-medium">{{ todo.title }}</p>
              <span
                class="mt-1 inline-block rounded px-1.5 py-0.5 text-xs"
                :class="todo.tagColor"
              >
                {{ todo.tag }}
              </span>
            </div>
          </div>
        </div>
      </Card>
    </div>
  </Page>
</template>
