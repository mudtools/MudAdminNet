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

defineOptions({ name: 'DocumentReport' });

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

const queryRange = computed(() => {
  const today = dayjs();
  if (rangePreset.value === 'custom' && customRange.value) {
    return {
      beginTime: customRange.value[0].startOf('day').toISOString(),
      endTime: customRange.value[1].endOf('day').toISOString(),
    };
  }
  const days =
    rangePreset.value === 'today' ? 0 : rangePreset.value === '30' ? 29 : 6;
  return {
    beginTime: today.subtract(days, 'day').startOf('day').toISOString(),
    endTime: today.endOf('day').toISOString(),
  };
});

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

const metricCards = computed(() => [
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
  {
    label: t('pages.document.report.metricRangeUpload'),
    value: overview.value.uploadCount.toLocaleString(),
  },
  {
    label: t('pages.document.report.metricRangeAccess'),
    value: overview.value.accessCount.toLocaleString(),
  },
]);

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
      smooth: true,
      type: 'line',
    },
    {
      data: trend.value.map((item) => item.accessCount),
      name: t('pages.document.report.access'),
      smooth: true,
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
      avoidLabelOverlap: false,
      center: ['50%', '45%'],
      data: byType.value.map((item) => ({
        name: item.fileSuffix
          ? `.${item.fileSuffix}`
          : t('pages.document.report.noExtension'),
        value: item.documentCount,
      })),
      label: { show: false },
      labelLine: { show: false },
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

async function load() {
  if (!canView) {
    return;
  }
  loading.value = true;
  error.value = '';
  try {
    const [overviewResult, typeResult, categoryResult, trendResult] =
      await Promise.all([
        documentReportOverview(queryRange.value),
        documentReportByType(queryRange.value),
        documentReportByCategory(queryRange.value),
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

async function exportReport(kind: 'category' | 'type') {
  try {
    const blob =
      kind === 'type'
        ? await documentReportByTypeExport(queryRange.value)
        : await documentReportByCategoryExport(queryRange.value);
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
        <div class="flex flex-wrap items-center gap-2">
          <Segmented
            v-model:value="rangePreset"
            :options="rangeOptions"
            @change="load"
          />
          <DatePicker.RangePicker
            v-if="rangePreset === 'custom'"
            v-model:value="customRange"
            @change="load"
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
        <div
          class="grid grid-cols-1 gap-3 sm:grid-cols-2 xl:grid-cols-3 2xl:grid-cols-6"
        >
          <Card v-for="metric in metricCards" :key="metric.label" size="small">
            <div class="text-muted-foreground text-xs">{{ metric.label }}</div>
            <div class="mt-2 text-xl font-semibold tabular-nums">
              {{ metric.value }}
            </div>
          </Card>
        </div>

        <Spin :spinning="loading">
          <Card
            :body-style="{ padding: '16px' }"
            class="mb-4"
            :title="$t('pages.document.report.trendTitle')"
          >
            <Empty
              v-if="!loading && trend.length === 0"
              :description="$t('pages.document.report.noTrend')"
            />
            <BaseChart v-else :option="trendOption" height="280px" />
          </Card>
          <div class="mb-2 flex justify-end gap-2">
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
                v-if="!loading && byType.length === 0"
                :description="false"
              />
            </Card>
            <Card
              :body-style="{ padding: '16px' }"
              :title="$t('pages.document.report.categoryDetail')"
            >
              <Table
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
                v-if="!loading && byCategory.length === 0"
                :description="false"
              />
            </Card>
          </div>
        </Spin>
      </template>
    </div>
  </Page>
</template>
