<script setup lang="ts">
import { cloneVNode, computed, isVNode } from 'vue';

import { Pagination } from 'antdv-next';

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
function renderPager(target: number, type: string, element: any) {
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
.proofread-pager :deep(.ant-pagination-item:has(.is-red)) {
  border-color: #ef4444;
}

.proofread-pager :deep(.ant-pagination-item:has(.is-orange)) {
  border-color: #f59e0b;
}

.proofread-pager :deep(.ant-pagination-item:has(.is-green)) {
  border-color: #16a34a;
}
</style>
