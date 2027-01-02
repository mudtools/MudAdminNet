<script setup lang="ts" generic="T extends Record<string, any>">
import { computed, ref, watch } from 'vue';

import { ExclamationCircleOutlined } from '@antdv-next/icons';
import { useI18n } from '@mud/ui/locales';
import { Button, Empty, Pagination, Skeleton } from 'antdv-next';

defineOptions({ name: 'CardViewPanel' });

const props = withDefaults(
  defineProps<{
    /** 固定列数（3/4）；<=0 时按 gridMinWidth 自适应 */
    columns?: number;
    /** 加载完成且无数据时的提示文案 */
    emptyText?: string;
    errorMessage?: string;
    /** 是否处于筛选态：空态展示筛选用文案与清空筛选按钮 */
    filtered?: boolean;
    /** 卡片栅格最小列宽（px） */
    gridMinWidth?: number;
    /** 总数小于等于一页时隐藏分页器 */
    hideOnSinglePage?: boolean;
    /** 当前页码，从 1 开始 */
    pageNum?: number;
    /** 每页条数 */
    pageSize?: number;
    /** 每页条数选项 */
    pageSizeOptions?: number[];
    /** 后台静默刷新中：保留快照并显示细进度条 */
    refreshing?: boolean;
    /** 行主键字段名，默认 id */
    rowKey?: string;
    /** 当前页卡片数据 */
    rows: T[];
    /** 数据状态 */
    status?: 'error' | 'loading' | 'success';
    /** 真实总数，默认 rows.length */
    total?: number;
  }>(),
  {
    columns: 0,
    emptyText: '',
    errorMessage: '',
    filtered: false,
    gridMinWidth: 300,
    hideOnSinglePage: false,
    pageNum: 1,
    pageSize: 12,
    pageSizeOptions: () => [12, 24, 48],
    refreshing: false,
    rowKey: 'id',
    status: 'success',
    total: undefined,
  },
);

const emit = defineEmits<{
  clearFilters: [];
  retry: [];
  'update:pageNum': [page: number];
  'update:pageSize': [size: number];
}>();

defineSlots<{
  /** 单张卡片：由页面渲染各自的业务卡片组件 */
  default: (props: { index: number; record: T }) => any;
  /** 空态：未提供时使用 emptyText 文案 */
  empty?: () => any;
  /** 面板顶部扩展区（结果计数、批量条等） */
  header?: () => any;
}>();

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

const dismissed = ref(false);
watch(
  () => props.status,
  (status) => {
    if (status === 'error') {
      dismissed.value = false;
    }
  },
);

const computedTotal = computed(() => props.total ?? props.rows.length);
const showPager = computed(
  () => !props.hideOnSinglePage || computedTotal.value > props.pageSize,
);
const showInitialSkeleton = computed(
  () => props.status === 'loading' && props.rows.length === 0,
);
const showInitialError = computed(
  () => props.status === 'error' && props.rows.length === 0,
);
const showStaleError = computed(
  () => props.status === 'error' && props.rows.length > 0 && !dismissed.value,
);
const skeletonCount = computed(() => Math.min(props.pageSize, 12));
const gridStyle = computed(() => ({
  display: 'grid',
  gap: '14px',
  gridTemplateColumns:
    props.columns && props.columns > 0
      ? `repeat(${props.columns}, minmax(0, 1fr))`
      : `repeat(auto-fill, minmax(min(100%, ${props.gridMinWidth}px), 1fr))`,
}));

const emptyDescription = computed(() =>
  props.filtered
    ? t('pages.common.noFilteredResults')
    : props.emptyText || t('pages.common.noData'),
);

function keyOf(record: T): number | string {
  return (record[props.rowKey] as number | string | undefined) ?? '';
}

function handlePageChange(page: number, size?: number) {
  if (typeof size === 'number' && size !== props.pageSize) {
    emit('update:pageSize', size);
    if (props.pageNum !== 1) {
      emit('update:pageNum', 1);
    }
    return;
  }
  if (page !== props.pageNum) {
    emit('update:pageNum', page);
  }
}

function handleSizeChange(_current: number, size: number) {
  if (size === props.pageSize) {
    return;
  }
  emit('update:pageSize', size);
  if (props.pageNum !== 1) {
    emit('update:pageNum', 1);
  }
}

function handleShowTotal(total: number) {
  return t('pages.common.totalCount', { total });
}
</script>

<template>
  <div class="flex h-full min-h-0 flex-1 flex-col overflow-hidden">
    <div v-if="$slots.header" class="shrink-0 px-3 pt-3">
      <slot name="header"></slot>
    </div>
    <div
      v-if="refreshing"
      class="bg-primary/30 h-0.5 w-full shrink-0"
      data-testid="card-refreshing"
    ></div>

    <div
      v-if="showStaleError"
      class="border-warning/30 bg-warning/10 text-warning mx-3 mt-3 flex shrink-0 items-center gap-2 rounded-md border px-3 py-1.5 text-xs"
      data-testid="card-refresh-error"
    >
      <span class="min-w-0 flex-1">
        {{ errorMessage || t('pages.common.refreshFailed') }}
      </span>
      <Button size="small" type="link" @click="emit('retry')">
        {{ t('pages.common.retry') }}
      </Button>
      <Button size="small" type="text" @click="dismissed = true">×</Button>
    </div>

    <div class="min-h-0 flex-1 overflow-y-auto p-3">
      <div v-if="showInitialSkeleton" :style="gridStyle">
        <div
          v-for="index in skeletonCount"
          :key="index"
          class="border-border rounded-lg border p-3"
          data-testid="card-skeleton"
        >
          <Skeleton active :paragraph="{ rows: 3 }" />
        </div>
      </div>

      <div
        v-else-if="showInitialError"
        class="flex flex-col items-center gap-3 py-10"
        data-testid="card-error"
      >
        <ExclamationCircleOutlined class="text-warning size-8" />
        <div class="text-muted-foreground text-sm">
          {{ errorMessage || t('pages.common.loadFailed') }}
        </div>
        <Button type="primary" @click="emit('retry')">
          {{ t('pages.common.retry') }}
        </Button>
      </div>

      <div
        v-else-if="rows.length === 0"
        class="flex flex-col items-center gap-2 py-10"
        :data-testid="filtered ? 'card-filtered-empty' : 'card-empty'"
      >
        <slot name="empty">
          <Empty :description="emptyDescription" />
        </slot>
        <Button v-if="filtered" type="link" @click="emit('clearFilters')">
          {{ t('pages.common.clearFilters') }}
        </Button>
      </div>

      <div
        v-else
        :class="{ 'card-board': props.columns > 0 }"
        :data-columns="props.columns > 0 ? props.columns : undefined"
        :style="gridStyle"
      >
        <template v-for="(record, index) in rows" :key="keyOf(record)">
          <slot :index="index" :record="record"></slot>
        </template>
      </div>
    </div>

    <div v-if="showPager" class="flex shrink-0 justify-end border-t px-3 py-2">
      <Pagination
        :current="pageNum"
        :page-size="pageSize"
        :page-size-options="pageSizeOptions.map(String)"
        :show-total="handleShowTotal"
        :total="computedTotal"
        show-quick-jumper
        show-size-changer
        @change="handlePageChange"
        @show-size-change="handleSizeChange"
      />
    </div>
  </div>
</template>
