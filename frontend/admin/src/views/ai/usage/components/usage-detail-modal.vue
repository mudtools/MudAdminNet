<script setup lang="ts">
import type {
  AiUsageDimension,
  AiUsageItem,
  AiUsageRecord,
} from '@/api/ai/usage/model';
import type { ID } from '@/api/common';
import type { VxeGridInstance, VxeGridProps } from 'vxe-table';

import { computed, nextTick, ref, useTemplateRef, watch } from 'vue';

import { aiUsageRecords } from '@/api/ai/usage';
import { withDefaultVxeGridOptions } from '@/components/vxe-table';
import { formatDateTime } from '@mud/foundation';
import { useI18n } from '@mud/ui/locales';
import { useVbenModal } from '@mud/ui/popup';
import { Alert, Empty, Tag } from 'antdv-next';
import { VxeGrid } from 'vxe-table';

import {
  formatCompactNumber,
  formatDurationMs,
  formatExactNumber,
} from '../format';

defineOptions({ name: 'AiUsageDetailModal' });

const props = withDefaults(
  defineProps<{
    days: number;
    deptId?: ID | null;
    deptName?: null | string;
    /** 聚合维度：model（默认）/ user / dept，决定明细过滤与标题主语 */
    dimension?: AiUsageDimension;
    modelKey?: null | string;
    modelName?: null | string;
    open: boolean;
    scene?: null | string;
    summary?: AiUsageItem | null;
    userId?: ID | null;
    userName?: null | string;
  }>(),
  { dimension: 'model' },
);
const emit = defineEmits<{ 'update:open': [value: boolean] }>();

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, number | string>) => string;
};

const PAGE_SIZE = 20;
const error = ref('');
let loadRequestSeq = 0;

const [BasicModal, modalApi] = useVbenModal({
  contentClass: 'usage-detail-content',
  footer: false,
  onOpenChange(isOpen) {
    if (!isOpen) {
      emit('update:open', false);
    }
  },
  width: 1180,
});

watch(
  () => props.open,
  (open) => {
    if (open) {
      modalApi.open();
    } else {
      void modalApi.close();
    }
  },
  { immediate: true },
);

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

const sceneLabel = computed(
  () =>
    SCENE_LABELS[props.scene as keyof typeof SCENE_LABELS]?.() ?? props.scene,
);

const sceneColor = computed(
  () => SCENE_COLORS[props.scene as keyof typeof SCENE_COLORS] ?? 'default',
);

/** 下钻目标名称：三种维度统一取展示名，缺失时退回主键 */
const targetName = computed(() => {
  if (props.dimension === 'user') {
    return props.userName || String(props.userId ?? '') || '-';
  }
  if (props.dimension === 'dept') {
    return props.deptName || String(props.deptId ?? '') || '-';
  }
  return props.modelName || props.modelKey || '-';
});

const title = computed(() =>
  t('pages.ai.usage.detailTitle', { name: targetName.value }),
);

/** 当前维度下明细的唯一过滤条件；缺任一即视为未选择目标 */
const hasTarget = computed(() => {
  if (props.dimension === 'user') {
    return props.userId != null;
  }
  if (props.dimension === 'dept') {
    return props.deptId != null;
  }
  return Boolean(props.modelKey);
});

const WINDOW_KEYS: Record<number, string> = {
  7: 'pages.ai.usage.last7Days',
  30: 'pages.ai.usage.last30Days',
  90: 'pages.ai.usage.last90Days',
};

const windowLabel = computed(() => {
  const key = WINDOW_KEYS[props.days];
  return key ? t(key) : t('pages.ai.usage.windowDays', { days: props.days });
});

function percent(value: number) {
  return `${(value * 100).toFixed(1)}%`;
}

/** 汇总条：紧凑口径给屏幕看，精确口径放悬浮提示里对账 */
function summaryLine(summary: AiUsageItem, compact: boolean) {
  const rate =
    summary.calls === 0
      ? 0
      : (summary.calls - summary.failures) / summary.calls;
  return t('pages.ai.usage.detailSummary', {
    calls: summary.calls,
    duration: compact
      ? formatDurationMs(summary.avgDurationMs)
      : `${formatExactNumber(summary.avgDurationMs)} ms`,
    failures: summary.failures,
    input: compact
      ? formatCompactNumber(summary.inputTokens)
      : formatExactNumber(summary.inputTokens),
    output: compact
      ? formatCompactNumber(summary.outputTokens)
      : formatExactNumber(summary.outputTokens),
    rate: percent(rate),
  });
}

const summaryText = computed(() =>
  props.summary ? summaryLine(props.summary, true) : '',
);
const summaryExact = computed(() =>
  props.summary ? summaryLine(props.summary, false) : '',
);

const columns = computed<VxeGridProps<AiUsageRecord>['columns']>(() => [
  {
    type: 'seq',
    title: t('pages.common.serial'),
    width: 60,
    align: 'center',
  },
  {
    field: 'createTime',
    title: t('pages.ai.usage.detailTime'),
    width: 170,
    align: 'center',
    slots: { default: 'createTime' },
  },
  {
    field: 'userName',
    title: t('pages.ai.usage.detailUser'),
    width: 130,
    align: 'center',
    slots: { default: 'userName' },
  },
  {
    field: 'status',
    title: t('pages.ai.usage.detailStatus'),
    width: 90,
    align: 'center',
    slots: { default: 'status' },
  },
  {
    field: 'type',
    title: t('pages.ai.usage.detailType'),
    width: 160,
    align: 'center',
    slots: { default: 'type' },
  },
  {
    field: 'degradedFrom',
    title: t('pages.ai.usage.detailDegradedFrom'),
    minWidth: 150,
    align: 'center',
    slots: { default: 'degradedFrom' },
  },
  {
    field: 'tokens',
    title: t('pages.ai.usage.tokens'),
    width: 180,
    align: 'right',
    slots: { default: 'tokens' },
  },
  {
    field: 'durationMs',
    title: t('pages.ai.usage.detailDuration'),
    width: 110,
    align: 'right',
    slots: { default: 'duration' },
  },
]);

const tableRef = useTemplateRef<VxeGridInstance<AiUsageRecord>>('tableRef');

const gridOptions = computed(() =>
  withDefaultVxeGridOptions<AiUsageRecord>({
    columns: columns.value,
    height: 'auto',
    id: 'ai-usage-detail-modal',
    keepSource: true,
    pagerConfig: { pageSize: PAGE_SIZE },
    proxyConfig: {
      autoLoad: false,
      showLoading: true,
      ajax: {
        query: async ({ page }) => {
          const current = ++loadRequestSeq;
          if (!hasTarget.value) {
            return { rows: [], total: 0 };
          }
          try {
            const result = await aiUsageRecords({
              days: props.days,
              deptId: props.deptId,
              modelKey: props.modelKey,
              pageNum: page.currentPage,
              pageSize: page.pageSize,
              scene: props.scene,
              userId: props.userId,
            });
            if (current === loadRequestSeq) {
              error.value = '';
            }
            return { rows: result.rows ?? [], total: result.total ?? 0 };
          } catch (caught) {
            if (current === loadRequestSeq) {
              error.value =
                caught instanceof Error
                  ? caught.message
                  : t('pages.ai.usage.detailLoadFailed');
            }
            return { rows: [], total: 0 };
          }
        },
      },
    },
    rowConfig: { keyField: 'id' },
    toolbarConfig: { enabled: false },
  }),
);

// 弹窗按需挂载内容，打开或下钻目标变化时等表格实例就绪后回到第一页查询
watch(
  () => [
    props.open,
    props.dimension,
    props.modelKey,
    props.userId,
    props.deptId,
    props.scene,
    props.days,
  ],
  ([open]) => {
    if (!open) {
      ++loadRequestSeq;
      error.value = '';
      return;
    }
    error.value = '';
    void nextTick(() => {
      void tableRef.value?.commitProxy('reload');
    });
  },
  { immediate: true },
);
</script>

<template>
  <BasicModal :title="title">
    <div class="flex h-full min-h-0 flex-col gap-3">
      <div class="flex shrink-0 flex-wrap items-center gap-2">
        <Tag :color="sceneColor">{{ sceneLabel }}</Tag>
        <span class="text-muted-foreground text-xs">{{ windowLabel }}</span>
        <span v-if="summary" class="text-xs" :title="summaryExact">
          {{ summaryText }}
        </span>
      </div>
      <Alert
        class="shrink-0"
        :message="$t('pages.ai.usage.detailScopeHint')"
        show-icon
        type="info"
      />
      <Alert
        v-if="error"
        class="shrink-0"
        :message="error"
        show-icon
        type="error"
      />
      <div class="usage-detail-table min-h-0 flex-1 overflow-hidden">
        <VxeGrid ref="tableRef" v-bind="gridOptions">
          <template #createTime="{ row }">
            <span class="text-xs whitespace-nowrap">
              {{ row.createTime ? formatDateTime(row.createTime) : '-' }}
            </span>
          </template>
          <template #userName="{ row }">
            <span class="text-xs">{{ row.userName || row.userId || '-' }}</span>
          </template>
          <template #status="{ row }">
            <Tag :color="row.success ? 'green' : 'red'">
              {{
                row.success
                  ? $t('pages.ai.usage.detailSuccess')
                  : $t('pages.ai.usage.detailFailure')
              }}
            </Tag>
          </template>
          <template #type="{ row }">
            <div class="flex flex-wrap items-center gap-1">
              <Tag v-if="row.isSubCall" color="purple">
                {{ $t('pages.ai.usage.detailSubCall') }}
              </Tag>
              <Tag :color="row.stream ? 'blue' : 'default'">
                {{
                  row.stream
                    ? $t('pages.ai.usage.detailStream')
                    : $t('pages.ai.usage.detailNonStream')
                }}
              </Tag>
            </div>
          </template>
          <template #degradedFrom="{ row }">
            <span class="text-xs">{{ row.degradedFrom || '-' }}</span>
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
              :title="`${formatExactNumber(row.durationMs)} ms`"
            >
              {{ formatDurationMs(row.durationMs) }}
            </span>
          </template>
          <template #empty>
            <div class="flex items-center justify-center py-8">
              <Empty
                :description="$t('pages.ai.usage.detailEmpty')"
                :image-size="60"
              />
            </div>
          </template>
        </VxeGrid>
      </div>
    </div>
  </BasicModal>
</template>

<style>
/*
 * 明细弹窗内容区随视口收敛：普通态按视口高度占满并裁掉外层滚动，
 * 只让表体滚动、分页贴底；全屏时由弹窗本体分配高度。
 */
.vben-modal .usage-detail-content {
  height: 80vh;
  max-height: calc(100vh - 180px);
  overflow: hidden;
}

.vben-modal .usage-detail-content > .vben-modal-content {
  height: 100%;
  min-height: 0;
}

.vben-modal.vben-modal-fullscreen .usage-detail-content {
  height: 100%;
  max-height: none;
}
</style>
