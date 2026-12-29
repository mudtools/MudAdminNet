<script setup lang="ts">
import type {
  AiFeedbackOverview,
  AiFeedbackQueryFilter,
  AiFeedbackRecordItem,
} from '@/api/ai/usage/model';
import type { Dayjs } from 'dayjs';
import type { VxeGridInstance, VxeGridProps } from 'vxe-table';

import { computed, nextTick, onMounted, ref, useTemplateRef, watch } from 'vue';

import { aiAgentList } from '@/api/ai/agent';
import { aiModelList } from '@/api/ai/model';
import { aiFeedbackList, aiFeedbackOverview } from '@/api/ai/usage';
import { withDefaultVxeGridOptions } from '@/components/vxe-table';
import { AI_FEEDBACK_REASONS, aiFeedbackReasonLabel } from '@mud/contracts/ai';
import { formatDateTime, toDayRangeParam } from '@mud/foundation';
import { useI18n } from '@mud/ui/locales';
import {
  Alert,
  Button,
  DateRangePicker,
  Empty,
  Segmented,
  Select,
  Spin,
  Tag,
} from 'antdv-next';
import { VxeGrid } from 'vxe-table';

import MetricCard from './metric-card.vue';

defineOptions({ name: 'AiUsageFeedbackPanel' });

const props = defineProps<{ days: number }>();

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, number | string>) => string;
};

type FeedbackRow = AiFeedbackRecordItem & { rowKey: string };

type MetricColor = 'destructive' | 'primary' | 'success' | 'warning';

interface FeedbackMetric {
  color: MetricColor;
  decimals?: number;
  icon: string;
  label: string;
  suffix?: string;
  value: number | string;
}

type RatingFilter = 'all' | 'bad' | 'good';

const PAGE_SIZE = 20;

const overview = ref<AiFeedbackOverview>();
const overviewError = ref('');
const overviewLoading = ref(false);

/** 列表筛选：查询按钮显式提交，时间区间未选时回退到页签窗口 */
const dateRange = ref<[Dayjs, Dayjs] | null>(null);
const rating = ref<RatingFilter>('all');
const modelKey = ref<string>();
const agentId = ref<number>();
const reasonTag = ref<string>();

const modelOptions = ref<{ label: string; value: string }[]>([]);
const agentOptions = ref<{ label: string; value: number }[]>([]);

const reasonOptions = AI_FEEDBACK_REASONS.map((item) => ({
  label: item.label,
  value: item.code,
}));

const ratingOptions = computed(() => [
  { label: t('pages.ai.usage.ratingAll'), value: 'all' },
  { label: t('pages.ai.usage.ratingGood'), value: 'good' },
  { label: t('pages.ai.usage.ratingBad'), value: 'bad' },
]);

const WINDOW_KEYS: Record<number, string> = {
  7: 'pages.ai.usage.last7Days',
  30: 'pages.ai.usage.last30Days',
  90: 'pages.ai.usage.last90Days',
};

const windowLabel = computed(() => {
  const key = WINDOW_KEYS[props.days];
  return key ? t(key) : t('pages.ai.usage.windowDays', { days: props.days });
});

const metrics = computed<FeedbackMetric[]>(() => {
  const data = overview.value;
  const likeRate = data?.likeRate ?? null;
  const feedbackRate = data?.feedbackRate ?? null;
  return [
    {
      color: 'primary',
      icon: 'icon-[lucide--message-square-text]',
      label: t('pages.ai.usage.fbTotalTurns'),
      value: data?.totalAssistantTurns ?? 0,
    },
    {
      color: 'success',
      icon: 'icon-[lucide--circle-check]',
      label: t('pages.ai.usage.fbRated'),
      value: data?.ratedCount ?? 0,
    },
    {
      color: 'success',
      icon: 'icon-[lucide--thumbs-up]',
      label: t('pages.ai.usage.fbGood'),
      value: data?.goodCount ?? 0,
    },
    {
      color: 'destructive',
      icon: 'icon-[lucide--thumbs-down]',
      label: t('pages.ai.usage.fbBad'),
      value: data?.badCount ?? 0,
    },
    {
      color: likeRate != null && likeRate < 0.7 ? 'warning' : 'success',
      decimals: 1,
      icon: 'icon-[lucide--percent]',
      label: t('pages.ai.usage.fbLikeRate'),
      suffix: '%',
      value: likeRate == null ? '—' : likeRate * 100,
    },
    {
      color: 'primary',
      decimals: 1,
      icon: 'icon-[lucide--gauge]',
      label: t('pages.ai.usage.fbCoverage'),
      suffix: '%',
      value: feedbackRate == null ? '—' : feedbackRate * 100,
    },
  ];
});

const columns = computed<VxeGridProps<FeedbackRow>['columns']>(() => [
  {
    type: 'seq',
    title: t('pages.common.serial'),
    width: 60,
    align: 'center',
  },
  {
    field: 'feedbackTime',
    title: t('pages.ai.usage.fbTime'),
    width: 170,
    align: 'center',
    slots: { default: 'feedbackTime' },
  },
  {
    field: 'userName',
    title: t('pages.ai.usage.fbUser'),
    width: 120,
    align: 'center',
    slots: { default: 'userName' },
  },
  {
    field: 'modelName',
    title: t('pages.ai.usage.fbModel'),
    minWidth: 180,
    slots: { default: 'model' },
  },
  {
    field: 'agentName',
    title: t('pages.ai.usage.fbAgent'),
    minWidth: 140,
    align: 'center',
    slots: { default: 'agent' },
  },
  {
    field: 'rating',
    title: t('pages.ai.usage.fbRating'),
    width: 90,
    align: 'center',
    slots: { default: 'rating' },
  },
  {
    field: 'reasonTags',
    title: t('pages.ai.usage.fbReasonTags'),
    minWidth: 170,
    slots: { default: 'reasonTags' },
  },
  {
    field: 'comment',
    title: t('pages.ai.usage.fbComment'),
    minWidth: 160,
    showOverflow: 'tooltip',
    slots: { default: 'comment' },
  },
  {
    field: 'contentSnippet',
    title: t('pages.ai.usage.fbSnippet'),
    minWidth: 240,
    showOverflow: 'tooltip',
    slots: { default: 'snippet' },
  },
  {
    field: 'citationCount',
    title: t('pages.ai.usage.fbCitations'),
    width: 100,
    align: 'right',
    slots: { default: 'citations' },
  },
]);

const error = ref('');
const tableRef = useTemplateRef<VxeGridInstance<FeedbackRow>>('tableRef');
let loadRequestSeq = 0;

function buildFilter(): AiFeedbackQueryFilter {
  const range = dateRange.value ? toDayRangeParam(dateRange.value) : {};
  return {
    ...range,
    agentId: agentId.value,
    // 显式时间区间优先；未选区间时按页签窗口回退，避免后端默认 30 天造成口径漂移
    days: props.days,
    modelKey: modelKey.value,
    reasonTag: reasonTag.value,
    rating: rating.value === 'all' ? undefined : rating.value,
  };
}

const gridOptions = computed(() =>
  withDefaultVxeGridOptions<FeedbackRow>({
    columns: columns.value,
    height: 'auto',
    id: 'ai-usage-feedback',
    keepSource: true,
    pagerConfig: { pageSize: PAGE_SIZE },
    proxyConfig: {
      autoLoad: false,
      showLoading: true,
      ajax: {
        query: async ({ page }) => {
          const current = ++loadRequestSeq;
          try {
            const result = await aiFeedbackList({
              ...buildFilter(),
              pageNum: page.currentPage,
              pageSize: page.pageSize,
            });
            if (current === loadRequestSeq) {
              error.value = '';
            }
            return {
              rows: (result.rows ?? []).map((row) => ({
                ...row,
                rowKey: `${row.sessionId}:${row.seq}`,
              })),
              total: result.total ?? 0,
            };
          } catch (caught) {
            if (current === loadRequestSeq) {
              error.value =
                caught instanceof Error
                  ? caught.message
                  : t('pages.ai.usage.fbLoadFailed');
            }
            return { rows: [], total: 0 };
          }
        },
      },
    },
    rowConfig: { keyField: 'rowKey' },
    toolbarConfig: { enabled: false },
  }),
);

/** 指标卡请求序号：快速切换窗口天数时丢弃过期响应，避免旧结果覆盖新结果 */
let overviewRequestSeq = 0;

async function loadOverview() {
  const seq = ++overviewRequestSeq;
  overviewLoading.value = true;
  try {
    const result = await aiFeedbackOverview(props.days);
    if (seq !== overviewRequestSeq) {
      return;
    }
    overview.value = result;
    overviewError.value = '';
  } catch (caught) {
    if (seq !== overviewRequestSeq) {
      return;
    }
    overview.value = undefined;
    overviewError.value =
      caught instanceof Error
        ? caught.message
        : t('pages.ai.usage.fbLoadFailed');
  } finally {
    if (seq === overviewRequestSeq) {
      overviewLoading.value = false;
    }
  }
}

async function reload() {
  error.value = '';
  await nextTick();
  await tableRef.value?.commitProxy('reload');
}

function handleReset() {
  dateRange.value = null;
  rating.value = 'all';
  modelKey.value = undefined;
  agentId.value = undefined;
  reasonTag.value = undefined;
  void reload();
}

/** 选项清单读取失败不阻断分析：仍可按「全部」查询 */
async function loadOptions() {
  try {
    const models = await aiModelList({ pageNum: 1, pageSize: 200 });
    modelOptions.value = (models.rows ?? []).map((item) => ({
      label: `${item.displayName}（${item.modelKey}）`,
      value: item.modelKey,
    }));
  } catch (caught) {
    console.error(caught);
  }

  try {
    const agents = await aiAgentList({ pageNum: 1, pageSize: 200 });
    agentOptions.value = (agents.rows ?? []).map((item) => ({
      label: item.name,
      value: Number(item.id),
    }));
  } catch (caught) {
    console.error(caught);
  }
}

// 页签窗口变化时指标卡与明细使用同一口径：先刷新指标，再回到第一页重查明细
watch(
  () => props.days,
  () => {
    void loadOverview();
    void reload();
  },
);

onMounted(() => {
  void loadOverview();
  void loadOptions();
  void reload();
});

defineExpose({ reload });
</script>

<template>
  <Spin
    :styles="{ root: { height: '100%' }, container: { height: '100%' } }"
    :delay="200"
    size="large"
    :spinning="overviewLoading"
  >
    <div class="flex h-full min-h-0 flex-col gap-3">
      <div
        class="enter-y card-box relative flex shrink-0 flex-wrap items-center justify-between gap-3 overflow-hidden p-4"
      >
        <div class="flex items-center gap-2">
          <span
            class="icon-[lucide--heart-handshake] text-primary size-5"
          ></span>
          <span class="text-[16px] font-medium">
            {{ $t('pages.ai.usage.viewFeedback') }}
          </span>
          <Tag color="blue">{{ windowLabel }}</Tag>
        </div>
        <span class="text-muted-foreground text-xs">
          {{ $t('pages.ai.usage.fbScopeHint') }}
        </span>
      </div>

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
        />
      </div>

      <div
        class="enter-y card-box flex min-h-0 flex-1 flex-col gap-3 overflow-hidden p-4"
      >
        <div class="flex shrink-0 flex-wrap items-end gap-3">
          <div class="flex flex-col gap-1">
            <span class="text-muted-foreground text-xs">
              {{ $t('pages.ai.usage.fbRating') }}
            </span>
            <Segmented
              :options="ratingOptions"
              :value="rating"
              @change="(value) => (rating = value as RatingFilter)"
            />
          </div>
          <div class="flex flex-col gap-1">
            <span class="text-muted-foreground text-xs">
              {{ $t('pages.ai.usage.fbModel') }}
            </span>
            <Select
              v-model:value="modelKey"
              allow-clear
              class="w-44"
              :options="modelOptions"
              :placeholder="$t('pages.ai.usage.fbModelPlaceholder')"
            />
          </div>
          <div class="flex flex-col gap-1">
            <span class="text-muted-foreground text-xs">
              {{ $t('pages.ai.usage.fbAgent') }}
            </span>
            <Select
              v-model:value="agentId"
              allow-clear
              class="w-40"
              :options="agentOptions"
              :placeholder="$t('pages.ai.usage.fbAgentPlaceholder')"
            />
          </div>
          <div class="flex flex-col gap-1">
            <span class="text-muted-foreground text-xs">
              {{ $t('pages.ai.usage.fbReasonTag') }}
            </span>
            <Select
              v-model:value="reasonTag"
              allow-clear
              class="w-36"
              :options="reasonOptions"
              :placeholder="$t('pages.ai.usage.fbReasonPlaceholder')"
            />
          </div>
          <div class="flex flex-col gap-1">
            <span class="text-muted-foreground text-xs">
              {{ $t('pages.ai.usage.fbTimeRange') }}
            </span>
            <DateRangePicker
              v-model:value="dateRange"
              class="w-60"
              value-format="YYYY-MM-DD"
            />
          </div>
          <div class="ml-auto flex items-center gap-2">
            <Button type="primary" @click="reload">
              {{ $t('pages.ai.usage.fbQuery') }}
            </Button>
            <Button @click="handleReset">
              {{ $t('pages.ai.usage.fbReset') }}
            </Button>
          </div>
        </div>

        <Alert
          v-if="overviewError"
          class="shrink-0"
          :message="overviewError"
          show-icon
          type="error"
        />
        <Alert
          v-if="error"
          class="shrink-0"
          :message="error"
          show-icon
          type="error"
        />

        <div class="min-h-0 flex-1 overflow-hidden">
          <VxeGrid ref="tableRef" class="pt-0 pb-2" v-bind="gridOptions">
            <template #feedbackTime="{ row }">
              <span class="text-xs whitespace-nowrap">
                {{ row.feedbackTime ? formatDateTime(row.feedbackTime) : '-' }}
              </span>
            </template>
            <template #userName="{ row }">
              <span class="text-xs">
                {{ row.userName || row.userId || '-' }}
              </span>
            </template>
            <template #model="{ row }">
              <div class="min-w-0">
                <div class="truncate">
                  {{ row.modelName || row.modelKey || '-' }}
                </div>
                <div class="text-muted-foreground truncate text-xs">
                  <span v-if="row.degradedFrom" class="text-warning">
                    {{ $t('pages.ai.usage.fbDegradedFrom') }}：{{
                      row.degradedFrom
                    }}
                  </span>
                  <span v-else>{{ row.modelKey }}</span>
                </div>
              </div>
            </template>
            <template #agent="{ row }">
              <span class="text-xs">
                {{ row.agentName || row.agentId || '-' }}
              </span>
            </template>
            <template #rating="{ row }">
              <Tag :color="row.rating === 'good' ? 'green' : 'red'">
                {{
                  row.rating === 'good'
                    ? $t('pages.ai.usage.ratingGood')
                    : $t('pages.ai.usage.ratingBad')
                }}
              </Tag>
            </template>
            <template #reasonTags="{ row }">
              <div class="flex flex-wrap justify-center gap-1">
                <template v-if="row.reasonTags.length > 0">
                  <Tag
                    v-for="code in row.reasonTags"
                    :key="code"
                    color="orange"
                  >
                    {{ aiFeedbackReasonLabel(code) }}
                  </Tag>
                </template>
                <Tag v-else color="default">-</Tag>
              </div>
            </template>
            <template #comment="{ row }">
              <span class="text-xs">{{ row.comment || '-' }}</span>
            </template>
            <template #snippet="{ row }">
              <span class="text-xs" :title="row.contentSnippet">
                {{ row.contentSnippet || '-' }}
              </span>
            </template>
            <template #citations="{ row }">
              <span class="tabular-nums">{{ row.citationCount }}</span>
            </template>
            <template #empty>
              <div class="flex items-center justify-center py-10">
                <Empty
                  :description="$t('pages.ai.usage.fbEmpty')"
                  :image-size="60"
                />
              </div>
            </template>
          </VxeGrid>
        </div>
      </div>
    </div>
  </Spin>
</template>
