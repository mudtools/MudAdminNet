<script setup lang="ts" generic="T extends Record<string, any>">
import type { TableColumnsType, TableProps } from 'antdv-next';

import { computed, useSlots } from 'vue';

import { useMudI18n } from '@mud/ui/locales';
import { Empty, Table } from 'antdv-next';

defineOptions({ name: 'DataTable', inheritAttrs: false });

const props = withDefaults(
  defineProps<{
    /** 是否铺满父容器剩余高度；父级需为有确定高度的纵向 flex 容器 */
    autoHeight?: boolean;
    columns: TableColumnsType<T>;
    dataSource?: T[];
    /** 空数据文案 */
    emptyText?: string;
    loading?: boolean;
    pagination?: TableProps<T>['pagination'];
    rowKey?: TableProps<T>['rowKey'];
    scroll?: TableProps<T>['scroll'];
    size?: 'large' | 'middle' | 'small';
  }>(),
  {
    autoHeight: true,
    dataSource: () => [],
    emptyText: '',
    loading: false,
    /** 显式给默认值避开 props 含 false 时的布尔转换，避免未传 pagination 被解析成关闭分页 */
    pagination: () => ({}),
    rowKey: 'id',
    size: 'middle',
  },
);

const emit = defineEmits<{
  change: [pagination: any, filters: any, sorter: any, extra: any];
}>();

const { t } = useMudI18n();

const slots = useSlots();

/** emptyText 统一由 empty-text 渲染，避免与透传插槽重复 */
const forwardSlots = computed(() =>
  Object.keys(slots).filter((name) => name !== 'emptyText'),
);

/**
 * 统一的全站分页交互：条数切换 + 总条数 + 快速跳页。
 * 页面可通过 pagination prop 覆盖任意默认项（含传 false 关闭分页）。
 */
const mergedPagination = computed(() => {
  const { pagination } = props;
  if (pagination === false) {
    return false;
  }
  return {
    showSizeChanger: true,
    showQuickJumper: true,
    showTotal: (total: number) => t('ui.dataTable.total', { total }),
    ...pagination,
  };
});

/**
 * scroll.y 交给父级计算（100%），不写死像素：
 * 窗口缩放、筛选区展开/收起后无需重新计算。
 */
const mergedScroll = computed<TableProps<T>['scroll']>(() => {
  const scroll = { ...(props.scroll ?? {}) };
  if (props.autoHeight && scroll.y === undefined) {
    scroll.y = '100%';
  }
  return scroll;
});

function handleChange(pagination: any, filters: any, sorter: any, extra: any) {
  emit('change', pagination, filters, sorter, extra);
}
</script>

<template>
  <div
    :class="
      autoHeight ? 'data-table data-table-auto min-h-0 flex-1' : 'data-table'
    "
  >
    <Table
      v-bind="$attrs"
      :columns="columns"
      :data-source="dataSource"
      :loading="loading"
      :pagination="mergedPagination"
      :row-key="rowKey"
      :scroll="mergedScroll"
      :size="size"
      @change="handleChange"
    >
      <template #emptyText>
        <slot name="emptyText">
          <Empty
            :description="emptyText || t('common.noData')"
            :image="Empty.PRESENTED_IMAGE_SIMPLE"
          />
        </slot>
      </template>
      <template v-for="name in forwardSlots" #[name]="slotProps">
        <slot :name="name" v-bind="slotProps ?? {}" />
      </template>
    </Table>
  </div>
</template>

<style scoped>
/*
 * 表格自适应高度：antd 的 scroll.y 只是表体的 max-height，行数少时表格会缩到内容高度，
 * 分页与表体之间留白。这里把 wrapper / spin / table 全部改为纵向 flex，由表体吃掉剩余空间，
 * 实现「表头固定 + 表体滚动 + 分页贴底」，行数与空数据状态都保持同一版式。
 */
.data-table-auto {
  display: flex;
  flex-direction: column;
  min-height: 0;
  overflow: hidden;
}

.data-table-auto :deep(.ant-table-wrapper) {
  display: flex;
  flex-direction: column;
  height: 100%;
  min-height: 0;
}

.data-table-auto :deep(.ant-spin),
.data-table-auto :deep(.ant-spin-nested-loading),
.data-table-auto :deep(.ant-spin-container),
.data-table-auto :deep(.ant-table),
.data-table-auto :deep(.ant-table-container) {
  display: flex;
  flex: 1;
  flex-direction: column;
  min-height: 0;
}

.data-table-auto :deep(.ant-table-header),
.data-table-auto :deep(.ant-table-pagination) {
  flex: none;
}

.data-table-auto :deep(.ant-table-body) {
  flex: 1;
  min-height: 0;
}

/* 空数据时让占位区吃掉表体高度并垂直居中，避免大片留白看起来像表格没撑开 */
.data-table-auto :deep(.ant-table-body > table:has(.ant-table-placeholder)) {
  height: 100%;
}

.data-table-auto
  :deep(.ant-table-tbody > tr.ant-table-placeholder > .ant-table-cell) {
  vertical-align: middle;
}
</style>
