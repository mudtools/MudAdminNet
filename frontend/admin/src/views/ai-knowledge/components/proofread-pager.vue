<script setup lang="ts">
import { cloneVNode, computed, isVNode } from 'vue';

import { Pagination } from 'antdv-next';

type PagerItemRender = NonNullable<
  InstanceType<typeof Pagination>['$props']['itemRender']
>;
type PagerNode = Parameters<PagerItemRender>[2];
type PagerType = Parameters<PagerItemRender>[1];
type PagerResult = ReturnType<PagerItemRender>;

const props = withDefaults(
  defineProps<{
    disabled?: boolean;
    lowConfidencePages?: number[];
    modifiedPages?: number[];
    page: number;
    pageCount: number;
    reviewedPages?: number[];
  }>(),
  {
    disabled: false,
    lowConfidencePages: () => [],
    modifiedPages: () => [],
    reviewedPages: () => [],
  },
);

const emit = defineEmits<{ change: [page: number] }>();

const reviewedSet = computed(() => new Set(props.reviewedPages));
const modifiedSet = computed(() => new Set(props.modifiedPages));
const lowSet = computed(() => new Set(props.lowConfidencePages));

/** 页码着色优先级：已审阅（绿）> 已修改（橙）> 低置信（红） */
function pageColor(target: number) {
  if (reviewedSet.value.has(target)) {
    return 'green';
  }
  if (modifiedSet.value.has(target)) {
    return 'orange';
  }
  if (lowSet.value.has(target)) {
    return 'red';
  }
  return '';
}

/** 原生分页页码挂语义标记类，样式侧据此描边区分已阅 / 已改 / 低置信 */
function renderPager(
  target: number,
  type: PagerType,
  element: PagerNode,
): PagerResult {
  if (type !== 'page' || !isVNode(element)) {
    return element;
  }
  const color = pageColor(target);
  return color
    ? cloneVNode(element, { class: `proofread-page-marker is-${color}` })
    : element;
}
</script>

<template>
  <Pagination
    class="proofread-pager"
    :current="page"
    :disabled="disabled"
    :page-size="1"
    show-quick-jumper
    size="small"
    :total="pageCount"
    :item-render="renderPager"
    @change="(target: number) => emit('change', target)"
  />
</template>

<style scoped>
.proofread-pager {
  padding: 0 2px;
}

.proofread-pager :deep(.ant-pagination-item) {
  border-color: var(--ant-color-border);
  border-radius: 8px;
  transition: all 0.16s ease;
}

.proofread-pager :deep(.ant-pagination-item a) {
  font-weight: 500;
  color: var(--ant-color-text-secondary);
}

.proofread-pager :deep(.ant-pagination-item:hover) {
  background: var(--ant-color-primary-bg);
  border-color: var(--ant-color-primary-border);
}

.proofread-pager :deep(.ant-pagination-item:hover a) {
  color: var(--ant-color-primary);
}

.proofread-pager :deep(.ant-pagination-item-active) {
  background: linear-gradient(
    135deg,
    var(--ant-color-primary) 0%,
    var(--ant-color-primary-active) 100%
  );
  border-color: transparent;
  box-shadow: 0 2px 8px rgb(0 0 0 / 20%);
}

.proofread-pager :deep(.ant-pagination-item-active a) {
  color: #fff;
}

.proofread-pager :deep(.ant-pagination-prev .ant-pagination-item-link),
.proofread-pager :deep(.ant-pagination-next .ant-pagination-item-link) {
  border-color: var(--ant-color-border);
  border-radius: 8px;
  transition: all 0.16s ease;
}

.proofread-pager
  :deep(
    .ant-pagination-prev:not(.ant-pagination-disabled):hover
      .ant-pagination-item-link
  ),
.proofread-pager
  :deep(
    .ant-pagination-next:not(.ant-pagination-disabled):hover
      .ant-pagination-item-link
  ) {
  color: var(--ant-color-primary);
  background: var(--ant-color-primary-bg);
  border-color: var(--ant-color-primary-border);
}

.proofread-pager :deep(.ant-pagination-options-quick-jumper) {
  color: var(--ant-color-text-tertiary);
}

.proofread-pager :deep(.ant-pagination-options-quick-jumper input) {
  border-color: var(--ant-color-border);
  border-radius: 8px;
  transition: all 0.16s ease;
}

.proofread-pager :deep(.ant-pagination-options-quick-jumper input:hover) {
  border-color: var(--ant-color-primary-border-hover);
}

.proofread-pager :deep(.ant-pagination-options-quick-jumper input:focus) {
  border-color: var(--ant-color-primary);
  box-shadow: 0 0 0 2px var(--ant-color-primary-bg-hover);
}

.proofread-pager :deep(.ant-pagination-item:has(.is-red)) {
  border-color: var(--ant-color-error);
}

.proofread-pager :deep(.ant-pagination-item:has(.is-orange)) {
  border-color: var(--ant-color-warning);
}

.proofread-pager :deep(.ant-pagination-item:has(.is-green)) {
  border-color: var(--ant-color-success);
}
</style>
