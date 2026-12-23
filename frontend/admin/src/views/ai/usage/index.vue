<script setup lang="ts">
import type {
  AiUsageDimension,
  AiUsageItem,
  AiUsageOverview,
} from '@/api/ai/usage/model';
import type { VxeGridInstance, VxeGridListeners } from 'vxe-table';

import { computed, h, onMounted, ref, useTemplateRef } from 'vue';

import { aiUsageOverview } from '@/api/ai/usage';
import { Page } from '@/components';
import { withDefaultVxeGridOptions } from '@/components/vxe-table';
import { getDictOptions } from '@/utils/dict';
import { ReloadOutlined } from '@antdv-next/icons';
import { DictEnum } from '@mud/foundation';
import { useI18n } from '@mud/ui/locales';
import { Button, Empty, Segmented, Spin, Tag } from 'antdv-next';
import { VxeGrid } from 'vxe-table';

import FeedbackPanel from './components/feedback-panel.vue';
import MetricCard from './components/metric-card.vue';
import UsageDetailModal from './components/usage-detail-modal.vue';
import { usageColumns } from './data';
import {
  durationDisplay,
  formatCompactNumber,
  formatDurationMs,
  formatExactNumber,
} from './format';

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, number | string>) => string;
};

type UsageRow = AiUsageItem & { rowKey: string };

/** 聚合维度：模型 / 用户 / 部门，三种维度共用同一套口径与窗口，取值取字典 */
const dimension = ref<AiUsageDimension>('model');
const dimensionOptions = computed(() =>
  getDictOptions(DictEnum.AI_USAGE_DIMENSION),
);

/** 统计窗口（天）：后端夹在 [1, 90] */
const days = ref(7);

/** 页签：用量总览 / 回答反馈，同一权限码下并列，不新增菜单 */
const view = ref<'feedback' | 'overview'>('overview');
const viewOptions = computed(() => [
  { label: t('pages.ai.usage.viewOverview'), value: 'overview' },
  { label: t('pages.ai.usage.viewFeedback'), value: 'feedback' },
]);
const feedbackRef = useTemplateRef<{ reload: () => Promise<void> }>(
  'feedbackRef',
);

const loading = ref(false);
const overview = ref<AiUsageOverview>();

// 汇总行按「当前维度主键 + 场景」唯一，避免同一目标跨场景时行 id 冲突
function rowKeyOf(item: AiUsageItem) {
  const key =
    item.dimension === 'user'
      ? item.userId
      : item.dimension === 'dept'
        ? (item.deptId ?? 'na')
        : item.modelKey;
  return `${key ?? ''}:${item.scene}`;
}

const rows = computed<UsageRow[]>(() =>
  (overview.value?.items ?? []).map((item) => ({
    ...item,
    rowKey: rowKeyOf(item),
  })),
);

/** 明细分页：打开时冻结窗口天数，保证下钻口径与行内汇总一致 */
const detailOpen = ref(false);
const detailDays = ref(days.value);
const detailTarget = ref<null | UsageRow>(null);

const tableRef = useTemplateRef<VxeGridInstance<AiUsageItem>>('tableRef');

const gridOptions = computed(() =>
  withDefaultVxeGridOptions<AiUsageItem>({
    columns: usageColumns(dimension.value, (key) => t(key)),
    height: 'auto',
    keepSource: true,
    // 汇总表不分页，禁用全局分页条
    pagerConfig: { enabled: false },
    // 数据由 load() 手动灌入，关闭全局 proxyConfig.autoLoad 的代理查询
    proxyConfig: { autoLoad: false },
    rowConfig: { keyField: 'rowKey' },
    toolbarConfig: {
      slots: {
        buttons: 'toolbar-left',
      },
    },
    rowClassName: 'hover:cursor-pointer',
    id: 'ai-usage-index',
  }),
);

const gridEvents: VxeGridListeners = {
  cellClick: (event) => {
    openDetail(event.row as UsageRow);
  },
};

const SCENE_COLORS = {
  chat: 'blue',
  index: 'orange',
  retrieval: 'cyan',
  memory: 'purple',
} as const;

const SCENE_LABELS = {
  chat: () => t('pages.ai.usage.scenes.chat'),
  index: () => t('pages.ai.usage.scenes.index'),
  retrieval: () => t('pages.ai.usage.scenes.retrieval'),
  memory: () => t('pages.ai.usage.scenes.memory'),
} as const;

/** 当前维度下的目标名称：优先展示名，缺失时退回主键 */
function targetLabel(row: AiUsageItem) {
  if (row.dimension === 'user') {
    return row.userName || String(row.userId ?? '');
  }
  if (row.dimension === 'dept') {
    return row.deptName || String(row.deptId ?? '');
  }
  return row.modelName || row.modelKey;
}

/** 汇总标题随维度变化，避免「按模型汇总」出现在用户视图里 */
const summaryTitle = computed(() => {
  const key =
    dimension.value === 'user'
      ? 'pages.ai.usage.summaryUser'
      : dimension.value === 'dept'
        ? 'pages.ai.usage.summaryDept'
        : 'pages.ai.usage.summaryModel';
  return t(key);
});

/** 场景标签：未知场景原样展示，颜色退化为中性灰 */
function sceneLabel(row: AiUsageItem) {
  return SCENE_LABELS[row.scene as keyof typeof SCENE_LABELS]?.() ?? row.scene;
}

function sceneColor(row: AiUsageItem) {
  return SCENE_COLORS[row.scene as keyof typeof SCENE_COLORS] ?? 'default';
}

/** 成功率：后端给 0~1 的比例，这里转百分比（整体与单模型同一口径） */
function percent(value: number) {
  return `${(value * 100).toFixed(1)}%`;
}

function itemRate(row: AiUsageItem) {
  return row.calls === 0 ? 0 : (row.calls - row.failures) / row.calls;
}

/** 成功率进度条配色：与指标卡口径保持一致（90% / 70% 分档） */
function rateClass(rate: number) {
  if (rate >= 0.9) {
    return 'bg-success';
  }
  if (rate >= 0.7) {
    return 'bg-warning';
  }
  return 'bg-destructive';
}

type MetricColor = 'destructive' | 'primary' | 'success' | 'warning';

interface UsageMetric {
  color: MetricColor;
  decimals?: number;
  icon: string;
  label: string;
  suffix?: string;
  value: number | string;
  valueTitle?: string;
}

const metrics = computed<UsageMetric[]>(() => {
  const data = overview.value;
  const successRate = data?.successRate ?? 0;
  const inputTokens = data?.inputTokens ?? 0;
  const outputTokens = data?.outputTokens ?? 0;
  const duration = durationDisplay(data?.avgDurationMs ?? 0);

  return [
    {
      color: 'primary',
      icon: 'icon-[lucide--send]',
      label: t('pages.ai.usage.totalCalls'),
      value: data?.totalCalls ?? 0,
    },
    {
      color: successRate < 0.9 ? 'destructive' : 'success',
      decimals: 1,
      icon: 'icon-[lucide--circle-check]',
      label: t('pages.ai.usage.successRate'),
      suffix: '%',
      value: successRate * 100,
    },
    {
      color: 'destructive',
      icon: 'icon-[lucide--circle-x]',
      label: t('pages.ai.usage.failureCount'),
      value: data?.failures ?? 0,
    },
    {
      color: 'warning',
      icon: 'icon-[lucide--trending-down]',
      label: t('pages.ai.usage.degradedCalls'),
      value: data?.degradedCalls ?? 0,
    },
    {
      color: 'warning',
      icon: 'icon-[lucide--coins]',
      label: t('pages.ai.usage.tokens'),
      value: `${formatCompactNumber(inputTokens)} / ${formatCompactNumber(outputTokens)}`,
      valueTitle: `${formatExactNumber(inputTokens)} / ${formatExactNumber(outputTokens)}`,
    },
    {
      color: 'primary',
      decimals: duration.decimals,
      icon: 'icon-[lucide--timer]',
      label: t('pages.ai.usage.avgDuration'),
      suffix: duration.suffix,
      value: duration.value,
      valueTitle: `${formatExactNumber(data?.avgDurationMs ?? 0)} ms`,
    },
  ];
});

function openDetail(row: UsageRow) {
  detailTarget.value = row;
  detailDays.value = days.value;
  detailOpen.value = true;
}

async function load() {
  loading.value = true;
  try {
    overview.value = await aiUsageOverview({
      days: days.value,
      dimension: dimension.value,
    });
    await tableRef.value?.loadData(rows.value);
  } finally {
    loading.value = false;
  }
}

/** 显式用事件值再请求：不依赖 v-model 与 @change 的触发顺序 */
async function handleDaysChange(value: number | string) {
  days.value = Number(value);
  // 反馈页签自行监听窗口变化并刷新指标与明细，这里只驱动总览
  if (view.value === 'overview') {
    await load();
  }
}

function handleViewChange(value: number | string) {
  view.value = value as 'feedback' | 'overview';
}

async function handleDimensionChange(value: AiUsageDimension) {
  dimension.value = value;
  await load();
}

async function handleRefresh() {
  if (view.value === 'feedback') {
    await feedbackRef.value?.reload();
    return;
  }
  await load();
}

onMounted(load);
</script>

<template>
  <Page :auto-content-height="true">
    <Spin
      :styles="{ root: { height: '100%' }, container: { height: '100%' } }"
      :delay="200"
      size="large"
      :spinning="loading"
    >
      <div class="flex h-full flex-col gap-3">
        <div class="enter-y card-box relative overflow-hidden p-4">
          <div
            class="bg-primary/10 pointer-events-none absolute -top-16 -right-10 size-44 animate-pulse rounded-full blur-2xl"
          ></div>
          <span
            class="icon-[lucide--sparkles] text-primary/5 pointer-events-none absolute -right-2 -bottom-8 size-32"
          ></span>
          <div
            class="relative flex flex-wrap items-center justify-between gap-3"
          >
            <div class="flex items-center gap-3">
              <div
                class="bg-primary flex-center size-10 shrink-0 rounded-lg text-white shadow-sm"
              >
                <span class="icon-[lucide--chart-column] size-5"></span>
              </div>
              <div>
                <div class="text-[16px] font-medium">
                  {{ $t('pages.ai.usage.title') }}
                </div>
                <div class="text-muted-foreground mt-1 text-xs">
                  {{ $t('pages.ai.usage.subtitle') }}
                </div>
              </div>
            </div>
            <div class="flex items-center gap-3">
              <Segmented
                :options="[
                  { label: $t('pages.ai.usage.last7Days'), value: 7 },
                  { label: $t('pages.ai.usage.last30Days'), value: 30 },
                  { label: $t('pages.ai.usage.last90Days'), value: 90 },
                ]"
                :value="days"
                @change="handleDaysChange"
              />
              <Button
                :icon="h(ReloadOutlined)"
                :loading="loading"
                @click="handleRefresh"
              >
                {{ $t('pages.common.refresh') }}
              </Button>
            </div>
          </div>
        </div>

        <div class="enter-y flex shrink-0 items-center gap-3">
          <Segmented
            :options="viewOptions"
            :value="view"
            @change="handleViewChange"
          />
        </div>

        <div
          v-show="view === 'overview'"
          class="flex min-h-0 flex-1 flex-col gap-3"
        >
          <div
            class="enter-y grid shrink-0 grid-cols-2 gap-3 md:grid-cols-3 xl:grid-cols-6"
          >
            <MetricCard
              v-for="metric in metrics"
              :key="metric.label"
              :color="metric.color"
              :decimals="metric.decimals"
              :icon="metric.icon"
              :label="metric.label"
              :suffix="metric.suffix"
              :value="metric.value"
              :value-title="metric.valueTitle"
            />
          </div>

          <div
            class="enter-y card-box flex min-h-0 flex-1 flex-col overflow-hidden"
          >
            <VxeGrid
              ref="tableRef"
              class="pt-0 pb-2"
              v-bind="gridOptions"
              v-on="gridEvents"
            >
              <template #toolbar-left>
                <div class="flex flex-wrap items-center gap-3">
                  <Segmented
                    :options="dimensionOptions"
                    :value="dimension"
                    @change="
                      (value) =>
                        handleDimensionChange(value as AiUsageDimension)
                    "
                  />
                  <span
                    class="icon-[lucide--server] text-primary size-[18px]"
                  ></span>
                  <span class="text-[16px] font-medium">
                    {{ summaryTitle }}
                  </span>
                  <span class="text-muted-foreground ml-2 text-xs">
                    {{ $t('pages.ai.usage.detailHint') }}
                  </span>
                </div>
              </template>
              <template #model="{ row }">
                <div class="flex items-center gap-2.5">
                  <span
                    class="bg-primary/10 text-primary flex-center size-7 shrink-0 rounded-md"
                  >
                    <span class="icon-[lucide--bot] size-4"></span>
                  </span>
                  <div class="min-w-0">
                    <div class="truncate">
                      {{ row.modelName || row.modelKey }}
                    </div>
                    <div class="text-muted-foreground truncate text-xs">
                      {{ row.modelKey }}
                    </div>
                  </div>
                </div>
              </template>
              <template #target="{ row }">
                <div class="flex items-center gap-2.5">
                  <span
                    class="bg-primary/10 text-primary flex-center size-7 shrink-0 rounded-md"
                  >
                    <span
                      :class="
                        row.dimension === 'dept'
                          ? 'icon-[lucide--building-2] size-4'
                          : row.dimension === 'user'
                            ? 'icon-[lucide--user-round] size-4'
                            : 'icon-[lucide--bot] size-4'
                      "
                    ></span>
                  </span>
                  <div class="min-w-0">
                    <div class="truncate">{{ targetLabel(row) }}</div>
                    <div
                      v-if="row.dimension !== 'model'"
                      class="text-muted-foreground truncate text-xs"
                    >
                      {{ sceneLabel(row) }}
                    </div>
                  </div>
                </div>
              </template>
              <template #scene="{ row }">
                <Tag :color="sceneColor(row)">{{ sceneLabel(row) }}</Tag>
              </template>
              <template #failures="{ row }">
                <Tag :color="row.failures > 0 ? 'red' : 'green'">
                  {{ row.failures }}
                </Tag>
              </template>
              <template #successRate="{ row }">
                <div class="flex items-center gap-2">
                  <div
                    class="bg-muted h-1.5 w-14 shrink-0 overflow-hidden rounded-full"
                  >
                    <div
                      class="h-full rounded-full transition-all duration-500"
                      :class="rateClass(itemRate(row))"
                      :style="{ width: percent(itemRate(row)) }"
                    ></div>
                  </div>
                  <span class="tabular-nums">{{ percent(itemRate(row)) }}</span>
                </div>
              </template>
              <template #tokens="{ row }">
                <span
                  class="text-success tabular-nums"
                  :title="formatExactNumber(row.inputTokens)"
                >
                  {{ formatCompactNumber(row.inputTokens) }}
                </span>
                <span class="text-muted-foreground mx-1">/</span>
                <span
                  class="text-warning tabular-nums"
                  :title="formatExactNumber(row.outputTokens)"
                >
                  {{ formatCompactNumber(row.outputTokens) }}
                </span>
              </template>
              <template #duration="{ row }">
                <span
                  class="tabular-nums"
                  :title="`${formatExactNumber(row.avgDurationMs)} ms`"
                >
                  {{ formatDurationMs(row.avgDurationMs) }}
                </span>
              </template>
              <template #action="{ row }">
                <Button size="small" type="link" @click.stop="openDetail(row)">
                  {{ $t('pages.ai.usage.detailAction') }}
                </Button>
              </template>
              <template #empty>
                <div class="flex items-center justify-center py-10">
                  <Empty
                    :description="$t('pages.ai.usage.empty')"
                    :image-size="60"
                  />
                </div>
              </template>
            </VxeGrid>
          </div>
        </div>

        <FeedbackPanel
          v-if="view === 'feedback'"
          ref="feedbackRef"
          class="min-h-0 flex-1"
          :days="days"
        />
      </div>
    </Spin>

    <UsageDetailModal
      :days="detailDays"
      :dept-id="detailTarget?.deptId ?? null"
      :dept-name="detailTarget?.deptName ?? null"
      :dimension="detailTarget?.dimension ?? 'model'"
      :model-key="detailTarget?.modelKey ?? null"
      :model-name="detailTarget?.modelName ?? null"
      :open="detailOpen"
      :scene="detailTarget?.scene ?? null"
      :summary="detailTarget"
      :user-id="detailTarget?.userId ?? null"
      :user-name="detailTarget?.userName ?? null"
      @update:open="detailOpen = $event"
    />
  </Page>
</template>
