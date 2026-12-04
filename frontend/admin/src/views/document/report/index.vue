<script setup lang="ts">
import type {
  DocumentCategoryReportItem,
  DocumentReportOverview,
  DocumentTrendItem,
  DocumentTypeReportItem,
} from '@/api/document/model';
import type { EChartsOption } from 'echarts';
import type { Dayjs } from 'dayjs';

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

const { hasAccessByCodes } = useAccess();
const canView = hasAccessByCodes(['document:report:view']);
const loading = ref(false);
const error = ref('');
const trend = ref<DocumentTrendItem[]>([]);
const rangePreset = ref<'7' | '30' | 'custom' | 'today'>('7');
const customRange = ref<[Dayjs, Dayjs]>();

const rangeOptions = [
  { label: '今日', value: 'today' },
  { label: '近 7 天', value: '7' },
  { label: '近 30 天', value: '30' },
  { label: '自定义', value: 'custom' },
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
  { label: '文档总数', value: overview.value.documentCount.toLocaleString() },
  { label: '文档总大小', value: formatFileSize(overview.value.totalSize) },
  {
    label: '今日上传',
    value: overview.value.todayUploadCount.toLocaleString(),
  },
  {
    label: '今日访问',
    value: overview.value.todayAccessCount.toLocaleString(),
  },
  {
    label: '有效分享',
    value: overview.value.activeShareCount.toLocaleString(),
  },
  { label: '回收站数量', value: overview.value.recycleCount.toLocaleString() },
  {
    label: '区间上传',
    value: overview.value.uploadCount.toLocaleString(),
  },
  {
    label: '区间访问',
    value: overview.value.accessCount.toLocaleString(),
  },
]);

const trendOption = computed<EChartsOption>(() => ({
  color: [brandTokens.primary, brandTokens.chartPalette[1] ?? '#52c41a'],
  grid: { bottom: 10, containLabel: true, left: 10, right: 20, top: 40 },
  legend: { data: ['上传', '访问'], right: 10, top: 0 },
  series: [
    {
      data: trend.value.map((item) => item.uploadCount),
      name: '上传',
      smooth: true,
      type: 'line',
    },
    {
      data: trend.value.map((item) => item.accessCount),
      name: '访问',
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
        name: item.fileSuffix ? `.${item.fileSuffix}` : '无扩展名',
        value: item.documentCount,
      })),
      label: { show: false },
      labelLine: { show: false },
      name: '文档类型分布',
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
      name: '文档数量',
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
  { title: '文件类型', dataIndex: 'fileSuffix', key: 'fileSuffix', width: 160 },
  {
    title: '文档数量',
    dataIndex: 'documentCount',
    key: 'documentCount',
    width: 130,
  },
  { title: '总大小', dataIndex: 'totalSize', key: 'totalSize', width: 140 },
];

const categoryColumns = [
  {
    title: '分类',
    dataIndex: 'categoryName',
    key: 'categoryName',
    minWidth: 180,
  },
  {
    title: '文档数量',
    dataIndex: 'documentCount',
    key: 'documentCount',
    width: 130,
  },
  { title: '总大小', dataIndex: 'totalSize', key: 'totalSize', width: 140 },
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
    error.value = errorMessage(caught, '统计报表加载失败');
  } finally {
    loading.value = false;
  }
}

async function exportReport(
  kind: 'category' | 'type',
) {
  try {
    const blob =
      kind === 'type'
        ? await documentReportByTypeExport(queryRange.value)
        : await documentReportByCategoryExport(queryRange.value);
    downloadFileFromBlob({
      fileName: kind === 'type' ? '文档类型统计.xlsx' : '文档分类统计.xlsx',
      source: blob,
    });
  } catch (caught) {
    message.error(errorMessage(caught, '导出报表失败'));
  }
}

onMounted(load);
</script>

<template>
  <Page content-class="p-4 lg:p-6">
    <div class="flex flex-col gap-4">
      <div class="flex items-center justify-between gap-3">
        <div>
          <div class="text-lg font-medium">文档统计报表</div>
          <div class="text-muted-foreground text-xs">
            统计范围与文档列表一致；“今日”按 UTC+8
            自然日计算，访问次数包含预览、下载和分享内容访问。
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
            刷新
          </Button>
        </div>
      </div>

      <Alert v-if="error" :message="error" type="error" show-icon />
      <Empty v-if="!canView" description="无权查看文档统计报表" />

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
            title="访问趋势"
          >
            <Empty
              v-if="!loading && trend.length === 0"
              description="暂无趋势数据"
            />
            <BaseChart v-else :option="trendOption" height="280px" />
          </Card>
          <div class="mb-2 flex justify-end gap-2">
            <Space>
              <Button
                :icon="h(DownloadOutlined)"
                @click="exportReport('type')"
              >
                导出类型统计
              </Button>
              <Button
                :icon="h(DownloadOutlined)"
                @click="exportReport('category')"
              >
                导出分类统计
              </Button>
            </Space>
          </div>
          <div class="grid grid-cols-1 gap-4 xl:grid-cols-3">
            <Card :body-style="{ padding: '16px' }" title="文档类型分布">
              <Empty
                v-if="!loading && byType.length === 0"
                description="暂无类型数据"
              />
              <BaseChart v-else :option="typeOption" height="300px" />
            </Card>
            <Card
              class="xl:col-span-2"
              :body-style="{ padding: '16px' }"
              title="分类文档分布"
            >
              <Empty
                v-if="!loading && byCategory.length === 0"
                description="暂无分类数据"
              />
              <BaseChart v-else :option="categoryOption" height="300px" />
            </Card>
          </div>

          <div class="grid grid-cols-1 gap-4 xl:grid-cols-2">
            <Card :body-style="{ padding: '16px' }" title="类型明细">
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
                      record.fileSuffix ? `.${record.fileSuffix}` : '无扩展名'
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
            <Card :body-style="{ padding: '16px' }" title="分类明细">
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
