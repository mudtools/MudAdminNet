<script setup lang="ts">
import type { Component } from 'vue';

import { computed } from 'vue';

import {
  ApartmentOutlined,
  BranchesOutlined,
  NodeIndexOutlined,
  UserOutlined,
} from '@antdv-next/icons';

import { useCanvasTheme } from '../core/canvas-theme';

defineOptions({ name: 'EdgeTooltip' });

const props = withDefaults(
  defineProps<{
    /** 浮层位置（视口坐标，来自边「+」mouseenter 事件） */
    position?: { x: number; y: number };
    /** 关联的边 model */
    tooltipEdge?: Record<string, any>;
  }>(),
  { position: () => ({ x: 0, y: 0 }), tooltipEdge: () => ({}) },
);

const emit = defineEmits<{
  (e: 'closeTooltip'): void;
  (e: 'optionClick', item: Record<string, any>): void;
}>();

const { themeColors } = useCanvasTheme();

/** icon 字段即节点类型（容器按 between/网关分发 core/mimic 拓扑操作） */
const options: { icon: string; label: string; component: Component }[] = [
  { icon: 'between', label: '审批节点', component: UserOutlined },
  { icon: 'serial', label: '互斥网关', component: BranchesOutlined },
  { icon: 'parallel', label: '并行网关', component: ApartmentOutlined },
  { icon: 'inclusive', label: '包含网关', component: NodeIndexOutlined },
];

const tooltipStyle = computed(() => ({
  top: `${props.position.y}px`,
  left: `${props.position.x + 20}px`,
  backgroundColor: themeColors.value.tooltipBg,
  border: `1px solid ${themeColors.value.tooltipBorder}`,
  boxShadow: themeColors.value.tooltipShadow,
  color: themeColors.value.tooltipColor,
}));

function handleTooltipEnter() {
  window.isTooltipHovered = true;
}

function handleTooltipLeave() {
  window.isTooltipHovered = false;
  emit('closeTooltip');
}

function handleClick(item: { icon: string; label: string }) {
  emit('optionClick', { ...item, tooltipEdge: props.tooltipEdge });
}
</script>

<template>
  <div
    :style="tooltipStyle"
    class="pointer-events-auto absolute z-[1000] flex w-max rounded-xl p-1.5 text-[13px]"
    @mouseenter="handleTooltipEnter"
    @mouseleave="handleTooltipLeave"
  >
    <div class="grid w-full grid-cols-2 gap-0.5">
      <div
        v-for="item in options"
        :key="item.icon"
        class="flex cursor-pointer items-center gap-2 rounded-lg py-1.5 pr-3.5 pl-2 whitespace-nowrap transition-colors hover:bg-[var(--wf-primary-lighter,#f0f7ff)]"
        @click="handleClick(item)"
      >
        <span
          class="flex size-[30px] shrink-0 items-center justify-center rounded-full bg-[var(--wf-primary-light,#e6f4ff)] text-[17px] text-[var(--wf-primary,#1677ff)]"
        >
          <component :is="item.component" />
        </span>
        <span>{{ item.label }}</span>
      </div>
    </div>
  </div>
</template>
