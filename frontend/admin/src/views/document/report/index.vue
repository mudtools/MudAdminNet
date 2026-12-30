<script setup lang="ts">
import type {
  DocumentCategoryReportItem,
  DocumentReportOverview,
  DocumentTrendItem,
  DocumentTypeReportItem,
} from '@/api/document/model';
import type { Dayjs } from 'dayjs';
import type { EChartsOption } from 'echarts';

import { computed, h, onMounted, ref } from 'vue';

import {
  documentReportByCategory,
  documentReportByCategoryExport,
  documentReportByType,
  documentReportByTypeExport,
  documentReportOverview,
  documentReportTrend,
} from '@/api/document';
import { Page } from '@/components';
import { useAccess } from '@/components/access';
import { downloadFileFromBlob } from '@/utils/download';
import BaseChart from '@/views/dashboard/analytics/components/base-chart.vue';
import { errorMessage, formatFileSize } from '@/views/document/shared';
import { DownloadOutlined, ReloadOutlined } from '@antdv-next/icons';
import { TinyColor } from '@ctrl/tinycolor';
import { brandTokens } from '@mud/styles/theme';
import { useMudI18n } from '@mud/ui/locales';
import {
  Alert,
  Button,
  Card,
  DatePicker,
  Empty,
  message,
  Segmented,
  Space,
  Spin,
  Table,
} from 'antdv-next';
import dayjs from 'dayjs';
import utc from 'dayjs/plugin/utc';

import MetricCard from './components/metric-card.vue';

defineOptions({ name: 'DocumentReport' });

// 报表统一按 UTC+8 自然日统计，启用 utc 插件以在任意浏览器时区下对齐全天后端口径。
dayjs.extend(utc);

const { t } = useMudI18n();

const { hasAccessByCodes } = useAccess();
const canView = hasAccessByCodes(['document:report:view']);
const loading = ref(false);
const error = ref('');
const trend = ref<DocumentTrendItem[]>([]);
const rangePreset = ref<'7' | '30' | 'custom' | 'today'>('7');
const customRange = ref<[Dayjs, Dayjs]>();

const rangeOptions = [
  { label: t('pages.document.report.rangeToday'), value: 'today' },
  { label: t('pages.document.report.range7'), value: '7' },
  { label: t('pages.document.report.range30'), value: '30' },
  { label: t('pages.document.report.rangeCustom'), value: 'custom' },
];

const isTodayRange = computed(() => rangePreset.value === 'today');

/** 当前区间的人类可读文案，用于「区间分析」分区标题。 */
const rangeLabel = computed(() => {
  if (rangePreset.value === 'today') {
    return t('pages.document.report.rangeToday');
  }
  if (rangePreset.value === '7') {
    return t('pages.document.report.range7');
  }
  if (rangePreset.value === '30') {
    return t('pages.document.report.range30');
  }
  if (customRange.value) {
    return `${customRange.value[0].format('YYYY-MM-DD')} ~ ${customRange.value[1].format('YYYY-MM-DD')}`;
  }
  return t('pages.document.report.rangeCustom');
});

/** 把「YYYY-MM-DD」日历日按东八区解释为当日 0 点对应的 UTC 时刻。 */
function utc8DayStart(dateStr: string): Dayjs {
  return dayjs.utc(`${dateStr}T00:00:00+08:00`);
}

/** 把「YYYY-MM-DD」日历日按东八区解释为当日 23:59:59.999 对应的 UTC 时刻。 */
function utc8DayEnd(dateStr: string): Dayjs {
  return dayjs.utc(`${dateStr}T23:59:59.999+08:00`);
}

/**
 * 报表时间范围：仅用于「区间上传/区间访问/访问趋势」。
 * 自定义未选日期时返回 null，交由 load 早退，避免以默认区间误请求。
 */
const queryRange = computed<null | { beginTime: string; endTime: string }>(
  () => {
    if (rangePreset.value === 'custom') {
      if (!customRange.value) {
        return null;
      }
      return {
        beginTime: utc8DayStart(
          customRange.value[0].format('YYYY-MM-DD'),
        ).toISOString(),
        endTime: utc8DayEnd(
          customRange.value[1].format('YYYY-MM-DD'),
        ).toISOString(),
      };
    }
    const todayStr = dayjs().utcOffset(8).format('YYYY-MM-DD');
    const days =
      rangePreset.value === 'today' ? 0 : rangePreset.value === '30' ? 29 : 6;
    const beginStr = dayjs
      .utc(todayStr)
      .subtract(days, 'day')
      .format('YYYY-MM-DD');
    return {
      beginTime: utc8DayStart(beginStr).toISOString(),
      endTime: utc8DayEnd(todayStr).toISOString(),
    };
  },
);

const overview = ref<DocumentReportOverview>({
  accessCount: 0,
  activeShareCount: 0,
  documentCount: 0,
  recycleCount: 0,
  todayAccessCount: 0,
  todayUploadCount: 0,
  totalSize: '0',
  uploadCount: 0,
});
const byType = ref<DocumentTypeReportItem[]>([]);
const byCategory = ref<DocumentCategoryReportItem[]>([]);

type MetricColor = 'destructive' | 'primary' | 'success' | 'warning';

interface MetricItem {
  color: MetricColor;
  icon: string;
  label: string;
  value: number | string;
}

/** ① 数据总览：全部可见文档 + 今日快照，不随时间区间变化。 */
const overviewCards = computed<MetricItem[]>(() => [
  {
    color: 'primary',
    icon: 'icon-[lucide--file-text]',
    label: t('pages.document.report.metricDocumentCount'),
    value: overview.value.documentCount,
  },
  {
    color: 'success',
    icon: 'icon-[lucide--hard-drive]',
    label: t('pages.document.report.metricTotalSize'),
    value: formatFileSize(overview.value.totalSize),
  },
  {
    color: 'warning',
    icon: 'icon-[lucide--cloud-upload]',
    label: t('pages.document.report.metricTodayUpload'),
    value: overview.value.todayUploadCount,
  },
  {
    color: 'primary',
    icon: 'icon-[lucide--eye]',
    label: t('pages.document.report.metricTodayAccess'),
    value: overview.value.todayAccessCount,
  },
  {
    color: 'success',
    icon: 'icon-[lucide--share-2]',
    label: t('pages.document.report.metricActiveShare'),
    value: overview.value.activeShareCount,
  },
  {
    color: 'destructive',
    icon: 'icon-[lucide--trash-2]',
    label: t('pages.document.report.metricRecycleCount'),
    value: overview.value.recycleCount,
  },
]);

/** ② 区间分析：区间上传/区间访问，随所选区间变化；「今日」档与今日快照重复，故隐藏。 */
const rangeCards = computed<MetricItem[]>(() =>
  isTodayRange.value
    ? []
    : [
        {
          color: 'success',
          icon: 'icon-[lucide--upload]',
          label: t('pages.document.report.metricRangeUpload'),
          value: overview.value.uploadCount,
        },
        {
          color: 'warning',
          icon: 'icon-[lucide--activity]',
          label: t('pages.document.report.metricRangeAccess'),
          value: overview.value.accessCount,
        },
      ],
);

/** 趋势图是否有真实数据（后端会逐日填充 0 值，不能用长度判空）。 */
const trendHasData = computed(() =>
  trend.value.some(
    (item) => (item.uploadCount ?? 0) > 0 || (item.accessCount ?? 0) > 0,
  ),
);

const chartSecondaryColor = brandTokens.chartPalette[1] ?? '#52c41a';

function withOpacity(color: string, opacity: number): string {
  return new TinyColor(color).setAlpha(opacity).toRgbString();
}

const trendOption = computed<EChartsOption>(() => ({
  animationDuration: 1000,
  animationEasing: 'cubicOut',
  color: [brandTokens.primary, chartSecondaryColor],
  grid: { bottom: 10, containLabel: true, left: 10, right: 20, top: 48 },
  legend: {
    data: [
      t('pages.document.report.upload'),
      t('pages.document.report.access'),
    ],
    icon: 'roundRect',
    itemHeight: 4,
    itemWidth: 12,
    right: 10,
    top: 0,
  },
  series: [
    {
      areaStyle: {
        color: {
          colorStops: [
            { color: withOpacity(brandTokens.primary, 0.28), offset: 0 },
            { color: withOpacity(brandTokens.primary, 0.01), offset: 1 },
          ],
          type: 'linear',
          x: 0,
          x2: 0,
          y: 0,
          y2: 1,
        },
      },
      data: trend.value.map((item) => item.uploadCount),
      emphasis: { focus: 'series' },
      lineStyle: { width: 3 },
      name: t('pages.document.report.upload'),
      showSymbol: false,
      smooth: true,
      symbol: 'circle',
      symbolSize: 6,
      type: 'line',
    },
    {
      areaStyle: {
        color: {
          colorStops: [
            { color: withOpacity(chartSecondaryColor, 0.24), offset: 0 },
            { color: withOpacity(chartSecondaryColor, 0.01), offset: 1 },
          ],
          type: 'linear',
          x: 0,
          x2: 0,
          y: 0,
          y2: 1,
        },
      },
      data: trend.value.map((item) => item.accessCount),
      emphasis: { focus: 'series' },
      lineStyle: { width: 3 },
      name: t('pages.document.report.access'),
      showSymbol: false,
      smooth: true,
      symbol: 'circle',
      symbolSize: 6,
      type: 'line',
    },
  ],
  tooltip: {
    axisPointer: { crossStyle: { color: '#999' }, type: 'cross' },
    backgroundColor: 'rgba(255,255,255,0.95)',
    borderColor: '#eee',
    borderWidth: 1,
    textStyle: { color: '#333' },
    trigger: 'axis',
  },
  xAxis: {
    axisLabel: { color: '#999' },
    axisLine: { lineStyle: { color: '#e8e8e8' } },
    boundaryGap: false,
    data: trend.value.map((item) => dayjs(item.date).format('MM-DD')),
    type: 'category',
  },
  yAxis: {
    axisLabel: { color: '#999' },
    minInterval: 1,
    splitLine: { lineStyle: { color: '#f0f0f0', type: 'dashed' } },
    type: 'value',
  },
}));

const typeOption = computed<EChartsOption>(() => ({
  animationDuration: 900,
  animationEasing: 'cubicOut',
  color: brandTokens.chartPalette,
  legend: {
    bottom: 0,
    icon: 'circle',
    type: 'scroll',
  },
  series: [
    {
      avoidLabelOverlap: true,
      center: ['50%', '45%'],
      data: byType.value.map((item) => ({
        name: item.fileSuffix
          ? `.${item.fileSuffix}`
          : t('pages.document.report.noExtension'),
        value: item.documentCount,
      })),
      emphasis: {
        label: { fontSize: 16, fontWeight: 'bold', show: true },
        scaleSize: 8,
      },
      itemStyle: { borderColor: '#fff', borderRadius: 6, borderWidth: 2 },
      label: { formatter: '{b}\n{d}%', show: true },
      labelLine: { length: 8, length2: 8, show: true },
      name: t('pages.document.report.typeDistribution'),
      radius: ['45%', '70%'],
      type: 'pie',
    },
  ],
  tooltip: { trigger: 'item' },
}));

const categoryOption = computed<EChartsOption>(() => ({
  animationDuration: 900,
  animationEasing: 'cubicOut',
  color: [brandTokens.primary],
  grid: { bottom: 10, containLabel: true, left: 10, right: 20, top: 30 },
  series: [
    {
      barMaxWidth: 42,
      data: byCategory.value.map((item) => item.documentCount),
      itemStyle: {
        borderRadius: [6, 6, 0, 0],
        color: {
          colorStops: [
            { color: brandTokens.primary, offset: 0 },
            { color: withOpacity(brandTokens.primary, 0.45), offset: 1 },
          ],
          type: 'linear',
          x: 0,
          x2: 0,
          y: 0,
          y2: 1,
        },
      },
      name: t('pages.document.report.documentCount'),
      type: 'bar',
    },
  ],
  tooltip: { axisPointer: { type: 'shadow' }, trigger: 'axis' },
  xAxis: {
    axisLabel: { interval: 0, rotate: byCategory.value.length > 8 ? 30 : 0 },
    data: byCategory.value.map((item) => item.categoryName),
    type: 'category',
  },
  yAxis: {
    axisLabel: {
      formatter: (value: number) => String(Math.round(Number(value))),
    },
    minInterval: 1,
    splitLine: { lineStyle: { type: 'dashed' } },
    type: 'value',
  },
}));

const typeColumns = [
  {
    title: t('pages.document.report.fileType'),
    dataIndex: 'fileSuffix',
    key: 'fileSuffix',
    width: 160,
  },
  {
    title: t('pages.document.report.documentCount'),
    dataIndex: 'documentCount',
    key: 'documentCount',
    width: 130,
  },
  {
    title: t('pages.document.report.totalSize'),
    dataIndex: 'totalSize',
    key: 'totalSize',
    width: 140,
  },
];

const categoryColumns = [
  {
    title: t('pages.document.report.category'),
    dataIndex: 'categoryName',
    key: 'categoryName',
    minWidth: 180,
  },
  {
    title: t('pages.document.report.documentCount'),
    dataIndex: 'documentCount',
    key: 'documentCount',
    width: 130,
  },
  {
    title: t('pages.document.report.totalSize'),
    dataIndex: 'totalSize',
    key: 'totalSize',
    width: 140,
  },
];

/** 自定义范围：禁止未来日期，且跨度不超过一年（与后端 366 天限制一致）。 */
function disabledDate(current: Dayjs): boolean {
  if (!current) {
    return false;
  }
  const todayEnd = dayjs().utcOffset(8).endOf('day');
  if (current.isAfter(todayEnd, 'day')) {
    return true;
  }
  const start = customRange.value?.[0];
  if (start) {
    return Math.abs(current.diff(start, 'day')) > 366;
  }
  return false;
}

/** 区间快速切换时只采纳最后一次请求的结果，避免旧响应覆盖新图表 */
let latestLoadId = 0;

async function load() {
  if (!canView || queryRange.value === null) {
    return;
  }
  const requestId = ++latestLoadId;
  loading.value = true;
  error.value = '';
  try {
    // 类型/分类分布、明细与导出一律统计全部可见文档（与文档总数同口径），故不传时间区间。
    const [overviewResult, typeResult, categoryResult, trendResult] =
      await Promise.all([
        documentReportOverview(queryRange.value),
        documentReportByType(),
        documentReportByCategory(),
        documentReportTrend(queryRange.value),
      ]);
    if (requestId !== latestLoadId) {
      return;
    }
    overview.value = overviewResult ?? overview.value;
    byType.value = typeResult ?? [];
    byCategory.value = categoryResult ?? [];
    trend.value = trendResult ?? [];
  } catch (caught) {
    if (requestId === latestLoadId) {
      error.value = errorMessage(caught, t('pages.document.report.loadFailed'));
    }
  } finally {
    if (requestId === latestLoadId) {
      loading.value = false;
    }
  }
}

function onRangePresetChange(value: string) {
  // 切到自定义但尚未选日期时不请求，等待用户选择后再加载。
  if (value === 'custom') {
    customRange.value = undefined;
    return;
  }
  load();
}

function onCustomRangeChange(dates: Dayjs[] | null) {
  if (!dates || dates.length !== 2) {
    return;
  }
  load();
}

async function exportReport(kind: 'category' | 'type') {
  try {
    // 导出全量结构报表，与页面「文档结构」口径一致。
    const blob =
      kind === 'type'
        ? await documentReportByTypeExport()
        : await documentReportByCategoryExport();
    downloadFileFromBlob({
      fileName:
        kind === 'type'
          ? t('pages.document.report.exportTypeFileName')
          : t('pages.document.report.exportCategoryFileName'),
      source: blob,
    });
  } catch (caught) {
    message.error(
      errorMessage(caught, t('pages.document.report.exportFailed')),
    );
  }
}

onMounted(load);
</script>

<template>
  <Page content-class="p-4 lg:p-6">
    <div class="flex flex-col gap-4 lg:gap-6">
      <!-- 页头：标题、图标与区间控制 -->
      <div class="enter-y card-box relative overflow-hidden p-5">
        <div
          class="bg-primary/10 pointer-events-none absolute -top-16 -right-10 size-48 animate-pulse rounded-full blur-2xl"
        ></div>
        <span
          class="icon-[lucide--bar-chart-3] text-primary/5 pointer-events-none absolute -right-4 -bottom-10 size-36"
        ></span>
        <div class="relative flex flex-wrap items-center justify-between gap-3">
          <div class="flex items-center gap-3">
            <div
              class="bg-primary flex-center size-11 shrink-0 rounded-xl text-white shadow-sm"
            >
              <span class="icon-[lucide--file-text] size-6"></span>
            </div>
            <div>
              <div class="text-lg font-medium">
                {{ $t('pages.document.report.title') }}
              </div>
              <div class="text-muted-foreground text-xs">
                {{ $t('pages.document.report.subtitle') }}
              </div>
            </div>
          </div>
          <div v-if="canView" class="flex flex-wrap items-center gap-2">
            <Segmented
              v-model:value="rangePreset"
              :options="rangeOptions"
              @change="onRangePresetChange"
            />
            <DatePicker.RangePicker
              v-if="rangePreset === 'custom'"
              v-model:value="customRange"
              :disabled-date="disabledDate"
              @change="onCustomRangeChange"
            />
            <Button :icon="h(ReloadOutlined)" :loading="loading" @click="load">
              {{ $t('pages.common.refresh') }}
            </Button>
          </div>
        </div>
      </div>

      <Alert v-if="error" :message="error" type="error" show-icon />
      <Empty
        v-if="!canView"
        :description="$t('pages.document.report.noPermission')"
      />

      <template v-else>
        <div
          class="enter-y bg-muted/50 text-muted-foreground flex items-start gap-2 rounded-lg px-3 py-2 text-xs"
        >
          <span
            class="icon-[lucide--shield-check] text-success mt-0.5 size-3.5 shrink-0"
          ></span>
          <span>{{ $t('pages.document.report.scopeNotice') }}</span>
        </div>

        <!-- ① 数据总览：全部可见文档 + 今日快照 -->
        <div class="enter-y flex flex-col gap-3">
          <div class="flex items-baseline gap-2">
            <span
              class="bg-primary/10 text-primary flex-center size-7 rounded-lg"
            >
              <span class="icon-[lucide--layout-dashboard] size-4"></span>
            </span>
            <div class="text-base font-medium">
              {{ $t('pages.document.report.sectionOverview') }}
            </div>
            <div class="text-muted-foreground text-xs">
              {{ $t('pages.document.report.scopeOverview') }}
            </div>
          </div>
          <div
            class="grid grid-cols-1 gap-3 sm:grid-cols-2 lg:grid-cols-3 2xl:grid-cols-6"
          >
            <MetricCard
              v-for="metric in overviewCards"
              :key="metric.label"
              :color="metric.color"
              :icon="metric.icon"
              :label="metric.label"
              :value="metric.value"
            />
          </div>
        </div>

        <!-- ② 区间分析：区间上传/区间访问 + 访问趋势 -->
        <div class="enter-y flex flex-col gap-3">
          <div class="flex items-baseline gap-2">
            <span
              class="bg-success/10 text-success flex-center size-7 rounded-lg"
            >
              <span class="icon-[lucide--calendar-range] size-4"></span>
            </span>
            <div class="text-base font-medium">
              {{ $t('pages.document.report.sectionRange') }}
            </div>
            <div class="text-muted-foreground text-xs">
              {{ rangeLabel }} · {{ $t('pages.document.report.scopeRange') }}
            </div>
          </div>

          <Alert
            v-if="rangePreset === 'custom' && !customRange"
            :message="$t('pages.document.report.customRangeRequired')"
            type="info"
            show-icon
          />

          <template v-else>
            <div
              v-if="rangeCards.length > 0"
              class="grid grid-cols-1 gap-3 sm:grid-cols-2"
            >
              <MetricCard
                v-for="metric in rangeCards"
                :key="metric.label"
                :color="metric.color"
                :icon="metric.icon"
                :label="metric.label"
                :value="metric.value"
              />
            </div>

            <Spin :spinning="loading">
              <Card
                class="hover:shadow-float transition-shadow duration-300"
                :body-style="{ padding: '16px' }"
              >
                <template #title>
                  <div class="flex items-center gap-2">
                    <span
                      class="icon-[lucide--activity] text-primary size-[18px]"
                    ></span>
                    <span>{{ $t('pages.document.report.trendTitle') }}</span>
                  </div>
                </template>
                <div
                  v-if="isTodayRange"
                  class="text-muted-foreground py-8 text-center text-sm"
                >
                  {{ $t('pages.document.report.trendTodayHint') }}
                </div>
                <Empty
                  v-else-if="!loading && !trendHasData"
                  :description="$t('pages.document.report.noTrend')"
                />
                <BaseChart v-else :option="trendOption" height="280px" />
              </Card>
            </Spin>
          </template>
        </div>

        <!-- ③ 文档结构：全部可见文档 -->
        <div class="enter-y flex flex-col gap-3">
          <div class="flex flex-wrap items-center justify-between gap-2">
            <div class="flex items-baseline gap-2">
              <span
                class="bg-warning/10 text-warning flex-center size-7 rounded-lg"
              >
                <span class="icon-[lucide--pie-chart] size-4"></span>
              </span>
              <div class="text-base font-medium">
                {{ $t('pages.document.report.sectionStructure') }}
              </div>
              <div class="text-muted-foreground text-xs">
                {{ $t('pages.document.report.scopeStructure') }}
              </div>
            </div>
            <Space>
              <Button :icon="h(DownloadOutlined)" @click="exportReport('type')">
                {{ $t('pages.document.report.exportType') }}
              </Button>
              <Button
                :icon="h(DownloadOutlined)"
                @click="exportReport('category')"
              >
                {{ $t('pages.document.report.exportCategory') }}
              </Button>
            </Space>
          </div>

          <div class="grid grid-cols-1 gap-4 xl:grid-cols-3">
            <Card
              class="hover:shadow-float transition-shadow duration-300"
              :body-style="{ padding: '16px' }"
            >
              <template #title>
                <div class="flex items-center gap-2">
                  <span
                    class="icon-[lucide--pie-chart] text-success size-[18px]"
                  ></span>
                  <span>{{
                    $t('pages.document.report.typeDistribution')
                  }}</span>
                </div>
              </template>
              <Empty
                v-if="!loading && byType.length === 0"
                :description="$t('pages.document.report.noType')"
              />
              <BaseChart v-else :option="typeOption" height="300px" />
            </Card>
            <Card
              class="hover:shadow-float transition-shadow duration-300 xl:col-span-2"
              :body-style="{ padding: '16px' }"
            >
              <template #title>
                <div class="flex items-center gap-2">
                  <span
                    class="icon-[lucide--bar-chart-3] text-warning size-[18px]"
                  ></span>
                  <span>{{
                    $t('pages.document.report.categoryDistribution')
                  }}</span>
                </div>
              </template>
              <Empty
                v-if="!loading && byCategory.length === 0"
                :description="$t('pages.document.report.noCategory')"
              />
              <BaseChart v-else :option="categoryOption" height="300px" />
            </Card>
          </div>

          <div class="grid grid-cols-1 gap-4 xl:grid-cols-2">
            <Card
              class="hover:shadow-float transition-shadow duration-300"
              :body-style="{ padding: '16px' }"
            >
              <template #title>
                <div class="flex items-center gap-2">
                  <span
                    class="icon-[lucide--file-text] text-primary size-[18px]"
                  ></span>
                  <span>{{ $t('pages.document.report.typeDetail') }}</span>
                </div>
              </template>
              <Table
                v-if="byType.length > 0"
                :columns="typeColumns"
                :data-source="byType"
                :pagination="false"
                row-key="fileSuffix"
                size="small"
              >
                <template #bodyCell="{ column, record }">
                  <template v-if="column.key === 'fileSuffix'">
                    {{
                      record.fileSuffix
                        ? `.${record.fileSuffix}`
                        : $t('pages.document.report.noExtension')
                    }}
                  </template>
                  <template v-else-if="column.key === 'totalSize'">
                    {{ formatFileSize(record.totalSize) }}
                  </template>
                </template>
              </Table>
              <Empty
                v-else-if="!loading"
                :description="$t('pages.document.report.noType')"
              />
            </Card>
            <Card
              class="hover:shadow-float transition-shadow duration-300"
              :body-style="{ padding: '16px' }"
            >
              <template #title>
                <div class="flex items-center gap-2">
                  <span
                    class="icon-[lucide--folder] text-warning size-[18px]"
                  ></span>
                  <span>{{ $t('pages.document.report.categoryDetail') }}</span>
                </div>
              </template>
              <Table
                v-if="byCategory.length > 0"
                :columns="categoryColumns"
                :data-source="byCategory"
                :pagination="false"
                row-key="categoryId"
                size="small"
              >
                <template #bodyCell="{ column, record }">
                  <template v-if="column.key === 'totalSize'">
                    {{ formatFileSize(record.totalSize) }}
                  </template>
                </template>
              </Table>
              <Empty
                v-else-if="!loading"
                :description="$t('pages.document.report.noCategory')"
              />
            </Card>
          </div>
        </div>
      </template>
    </div>
  </Page>
</template>
