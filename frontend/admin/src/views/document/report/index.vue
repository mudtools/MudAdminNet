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
import { brandTokens } from '@mud/styles/theme';
import { useI18n } from '@mud/ui/locales';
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

defineOptions({ name: 'DocumentReport' });

// 报表统一按 UTC+8 自然日统计，启用 utc 插件以在任意浏览器时区下对齐全天后端口径。
dayjs.extend(utc);

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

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

/** ① 数据总览：全部可见文档 + 今日快照，不随时间区间变化。 */
const overviewCards = computed(() => [
  {
    label: t('pages.document.report.metricDocumentCount'),
    value: overview.value.documentCount.toLocaleString(),
  },
  {
    label: t('pages.document.report.metricTotalSize'),
    value: formatFileSize(overview.value.totalSize),
  },
  {
    label: t('pages.document.report.metricTodayUpload'),
    value: overview.value.todayUploadCount.toLocaleString(),
  },
  {
    label: t('pages.document.report.metricTodayAccess'),
    value: overview.value.todayAccessCount.toLocaleString(),
  },
  {
    label: t('pages.document.report.metricActiveShare'),
    value: overview.value.activeShareCount.toLocaleString(),
  },
  {
    label: t('pages.document.report.metricRecycleCount'),
    value: overview.value.recycleCount.toLocaleString(),
  },
]);

/** ② 区间分析：区间上传/区间访问，随所选区间变化；「今日」档与今日快照重复，故隐藏。 */
const rangeCards = computed(() =>
  isTodayRange.value
    ? []
    : [
        {
          label: t('pages.document.report.metricRangeUpload'),
          value: overview.value.uploadCount.toLocaleString(),
        },
        {
          label: t('pages.document.report.metricRangeAccess'),
          value: overview.value.accessCount.toLocaleString(),
        },
      ],
);

/** 趋势图是否有真实数据（后端会逐日填充 0 值，不能用长度判空）。 */
const trendHasData = computed(() =>
  trend.value.some(
    (item) => (item.uploadCount ?? 0) > 0 || (item.accessCount ?? 0) > 0,
  ),
);

const trendOption = computed<EChartsOption>(() => ({
  color: [brandTokens.primary, brandTokens.chartPalette[1] ?? '#52c41a'],
  grid: { bottom: 10, containLabel: true, left: 10, right: 20, top: 40 },
  legend: {
    data: [
      t('pages.document.report.upload'),
      t('pages.document.report.access'),
    ],
    right: 10,
    top: 0,
  },
  series: [
    {
      data: trend.value.map((item) => item.uploadCount),
      name: t('pages.document.report.upload'),
      showSymbol: true,
      smooth: true,
      symbol: 'circle',
      symbolSize: 6,
      type: 'line',
    },
    {
      data: trend.value.map((item) => item.accessCount),
      name: t('pages.document.report.access'),
      showSymbol: true,
      smooth: true,
      symbol: 'circle',
      symbolSize: 6,
      type: 'line',
    },
  ],
  tooltip: { trigger: 'axis' },
  xAxis: {
    boundaryGap: false,
    data: trend.value.map((item) => dayjs(item.date).format('MM-DD')),
    type: 'category',
  },
  yAxis: { minInterval: 1, type: 'value' },
}));

const typeOption = computed<EChartsOption>(() => ({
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
  color: [brandTokens.primary],
  grid: { bottom: 10, containLabel: true, left: 10, right: 20, top: 30 },
  series: [
    {
      barMaxWidth: 42,
      data: byCategory.value.map((item) => item.documentCount),
      itemStyle: { borderRadius: [6, 6, 0, 0] },
      name: t('pages.document.report.documentCount'),
      type: 'bar',
    },
  ],
  tooltip: { trigger: 'axis' },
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

async function load() {
  if (!canView || queryRange.value === null) {
    return;
  }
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
    overview.value = overviewResult ?? overview.value;
    byType.value = typeResult ?? [];
    byCategory.value = categoryResult ?? [];
    trend.value = trendResult ?? [];
  } catch (caught) {
    error.value = errorMessage(caught, t('pages.document.report.loadFailed'));
  } finally {
    loading.value = false;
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
    <div class="flex flex-col gap-4">
      <div class="flex items-center justify-between gap-3">
        <div>
          <div class="text-lg font-medium">
            {{ $t('pages.document.report.title') }}
          </div>
          <div class="text-muted-foreground text-xs">
            {{ $t('pages.document.report.subtitle') }}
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

      <Alert v-if="error" :message="error" type="error" show-icon />
      <Empty
        v-if="!canView"
        :description="$t('pages.document.report.noPermission')"
      />

      <template v-else>
        <div class="text-muted-foreground text-xs">
          {{ $t('pages.document.report.scopeNotice') }}
        </div>

        <!-- ① 数据总览：全部可见文档 + 今日快照 -->
        <div class="flex flex-col gap-3">
          <div class="flex items-baseline gap-2">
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
            <Card
              v-for="metric in overviewCards"
              :key="metric.label"
              size="small"
            >
              <div class="text-muted-foreground text-xs">
                {{ metric.label }}
              </div>
              <div class="mt-2 text-xl font-semibold tabular-nums">
                {{ metric.value }}
              </div>
            </Card>
          </div>
        </div>

        <!-- ② 区间分析：区间上传/区间访问 + 访问趋势 -->
        <div class="flex flex-col gap-3">
          <div class="flex items-baseline gap-2">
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
              <Card
                v-for="metric in rangeCards"
                :key="metric.label"
                size="small"
              >
                <div class="text-muted-foreground text-xs">
                  {{ metric.label }}
                </div>
                <div class="mt-2 text-xl font-semibold tabular-nums">
                  {{ metric.value }}
                </div>
              </Card>
            </div>

            <Spin :spinning="loading">
              <Card
                :body-style="{ padding: '16px' }"
                :title="$t('pages.document.report.trendTitle')"
              >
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
        <div class="flex flex-col gap-3">
          <div class="flex items-center justify-between gap-2">
            <div class="flex items-baseline gap-2">
              <div class="text-base font-medium">
                {{ $t('pages.document.report.sectionStructure') }}
              </div>
              <div class="text-muted-foreground text-xs">
                {{ $t('pages.document.report.scopeStructure') }}
              </div>
            </div>
            <Space>
              <Button
                :icon="h(DownloadOutlined)"
                @click="exportReport('type')"
              >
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
              :body-style="{ padding: '16px' }"
              :title="$t('pages.document.report.typeDistribution')"
            >
              <Empty
                v-if="!loading && byType.length === 0"
                :description="$t('pages.document.report.noType')"
              />
              <BaseChart v-else :option="typeOption" height="300px" />
            </Card>
            <Card
              class="xl:col-span-2"
              :body-style="{ padding: '16px' }"
              :title="$t('pages.document.report.categoryDistribution')"
            >
              <Empty
                v-if="!loading && byCategory.length === 0"
                :description="$t('pages.document.report.noCategory')"
              />
              <BaseChart v-else :option="categoryOption" height="300px" />
            </Card>
          </div>

          <div class="grid grid-cols-1 gap-4 xl:grid-cols-2">
            <Card
              :body-style="{ padding: '16px' }"
              :title="$t('pages.document.report.typeDetail')"
            >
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
              :body-style="{ padding: '16px' }"
              :title="$t('pages.document.report.categoryDetail')"
            >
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
