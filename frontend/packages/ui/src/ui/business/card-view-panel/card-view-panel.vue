<script setup lang="ts" generic="T extends Record<string, any>">
import { h } from 'vue';

import { LeftOutlined, RightOutlined } from '@antdv-next/icons';
import { useI18n } from '@mud/ui/locales';
import { Button, Space, Spin } from 'antdv-next';

defineOptions({ name: 'CardViewPanel' });

const props = withDefaults(
  defineProps<{
    /** 加载完成且无数据时的提示文案 */
    emptyText?: string;
    /** 卡片栅格类，默认 1/2/3/4 列自适应 */
    gridClass?: string;
    /** 加载态 */
    loading?: boolean;
    /** 当前页码，从 1 开始 */
    pageNum?: number;
    /** 行主键字段名，默认 id */
    rowKey?: string;
    /** 当前页卡片数据 */
    rows: T[];
    /** 总页数，小于等于 1 时不渲染翻页器 */
    totalPages?: number;
  }>(),
  {
    emptyText: '',
    gridClass:
      'grid grid-cols-1 gap-3 sm:grid-cols-2 lg:grid-cols-3 2xl:grid-cols-4',
    loading: false,
    pageNum: 1,
    rowKey: 'id',
    totalPages: 1,
  },
);

const emit = defineEmits<{
  next: [];
  prev: [];
}>();

defineSlots<{
  /** 单张卡片：由页面渲染各自的业务卡片组件 */
  default: (props: { record: T }) => any;
  /** 空态：未提供时使用 emptyText 文案 */
  empty?: () => any;
}>();

const { t } = useI18n() as unknown as {
  t: (key: string) => string;
};

function keyOf(record: T): number | string {
  return (record[props.rowKey] as number | string | undefined) ?? '';
}
</script>

<template>
  <div class="flex h-full flex-col gap-3 overflow-auto p-3">
    <div class="min-h-0 flex-1">
      <Spin :spinning="loading">
        <template v-if="!loading && rows.length === 0">
          <slot name="empty">
            <div class="text-muted-foreground py-10 text-center text-sm">
              {{ emptyText }}
            </div>
          </slot>
        </template>
        <div v-else-if="rows.length > 0" :class="gridClass">
          <template v-for="record in rows" :key="keyOf(record)">
            <slot :record="record"></slot>
          </template>
        </div>
      </Spin>
    </div>

    <div v-if="totalPages > 1" class="flex shrink-0 justify-end">
      <Space>
        <Button
          :disabled="pageNum <= 1"
          :icon="h(LeftOutlined)"
          @click="emit('prev')"
        >
          {{ t('pages.common.previousPage') }}
        </Button>
        <span class="text-sm">{{ pageNum }} / {{ totalPages }}</span>
        <Button
          :disabled="pageNum >= totalPages"
          :icon="h(RightOutlined)"
          @click="emit('next')"
        >
          {{ t('pages.common.nextPage') }}
        </Button>
      </Space>
    </div>
  </div>
</template>
