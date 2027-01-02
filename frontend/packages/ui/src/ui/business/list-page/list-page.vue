<script setup lang="ts">
import { IconifyIcon } from '@mud/ui/icons';

defineOptions({ name: 'ListPage' });

withDefaults(
  defineProps<{
    /** 数量胶囊内容（记录总数） */
    count?: number | string;
    /** 标题右侧短描述，窄屏自动隐藏 */
    desc?: string;
    /** 页头图标（Iconify 名） */
    icon?: string;
    /** 页头标题（调用方直接传无「列表」后缀的菜单/业务名） */
    title?: string;
  }>(),
  {
    count: undefined,
    desc: '',
    icon: '',
    title: '',
  },
);

defineSlots<{
  /** 列表内容（表格 / 卡片栅格） */
  default?: () => any;
  /** 筛选面板（filter-card 内） */
  filter?: () => any;
  /** 吸底分页条（pager-bar 内） */
  pager?: () => any;
  /** 页头右侧工具区 */
  tools?: () => any;
}>();
</script>

<template>
  <div class="mud-list-page">
    <div v-if="$slots.filter" class="filter-card">
      <slot name="filter"></slot>
    </div>

    <section class="list-card">
      <header v-if="title || $slots.tools" class="list-head">
        <div class="flex min-w-0 items-center gap-2">
          <span v-if="icon" class="page-ic">
            <IconifyIcon class="size-4" :icon="icon" />
          </span>
          <span class="truncate text-[15px] font-semibold">{{ title }}</span>
          <span v-if="count !== undefined" class="cnt-pill">{{ count }}</span>
          <span v-if="desc" class="lt-desc">{{ desc }}</span>
        </div>
        <div
          class="list-tools flex shrink-0 flex-nowrap items-center justify-end gap-2"
        >
          <slot name="tools"></slot>
        </div>
      </header>

      <div class="table-wrap">
        <slot></slot>
      </div>

      <footer v-if="$slots.pager" class="pager-bar">
        <slot name="pager"></slot>
      </footer>
    </section>
  </div>
</template>
