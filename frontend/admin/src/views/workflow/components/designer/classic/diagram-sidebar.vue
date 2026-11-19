<script setup lang="ts">
import type { Component } from 'vue';

import { computed } from 'vue';

import {
  ApartmentOutlined,
  BranchesOutlined,
  NodeIndexOutlined,
  PlayCircleOutlined,
  StopOutlined,
  UserOutlined,
} from '@antdv-next/icons';

defineOptions({ name: 'DiagramSidebar' });

const props = defineProps<{
  /** 基础节点组（不传用内置默认；传 [] 隐藏分组） */
  flowNodes?: PaletteNode[];
  /** 网关节点组（不传用内置默认；传 [] 隐藏网关组） */
  gatewayNodes?: PaletteNode[];
}>();

const emit = defineEmits<{
  (
    e: 'dragInNode',
    type: string,
    properties: Record<string, any>,
    text: string,
  ): void;
}>();

interface PaletteNode {
  icon?: Component;
  label: string;
  properties?: Record<string, any>;
  text?: string;
  type: string;
}

const defaultFlowNodes: PaletteNode[] = [
  { type: 'start', text: '开始', label: '开始', icon: PlayCircleOutlined },
  {
    type: 'between',
    text: '中间节点',
    label: '中间节点',
    icon: UserOutlined,
    properties: { collaborativeWay: '1' },
  },
  { type: 'end', text: '结束', label: '结束', icon: StopOutlined },
];
const defaultGatewayNodes: PaletteNode[] = [
  { type: 'serial', text: '', label: '互斥网关', icon: BranchesOutlined },
  { type: 'parallel', text: '', label: '并行网关', icon: ApartmentOutlined },
  { type: 'inclusive', text: '', label: '包含网关', icon: NodeIndexOutlined },
];

const effectiveFlowNodes = computed(() => props.flowNodes ?? defaultFlowNodes);
const effectiveGatewayNodes = computed(
  () => props.gatewayNodes ?? defaultGatewayNodes,
);

/** 各类型图标底色（与画布节点语义色呼应） */
const iconBg: Record<string, string> = {
  start: 'bg-emerald-50 text-emerald-500',
  between: 'bg-blue-50 text-blue-500',
  end: 'bg-red-50 text-red-500',
  serial: 'bg-amber-50 text-amber-500',
  parallel: 'bg-cyan-50 text-cyan-500',
  inclusive: 'bg-purple-50 text-purple-500',
};

function handleDragInNode(item: PaletteNode) {
  emit('dragInNode', item.type, item.properties ?? {}, item.text ?? '');
}
</script>

<template>
  <div
    class="absolute top-16 left-3 z-10 flex w-[76px] flex-col overflow-hidden rounded-xl border border-[var(--wf-border-light,#f0f0f0)] bg-[var(--wf-sidebar-bg,#fff)] shadow-md select-none"
  >
    <div
      class="border-b border-[var(--wf-border-light,#f0f0f0)] px-1 pt-3 pb-2 text-center text-[13px] font-semibold tracking-widest text-[var(--wf-text-primary,#333)]"
    >
      基础节点
    </div>
    <div class="flex-1 overflow-y-auto px-1.5 py-2">
      <div class="flex flex-col gap-0.5">
        <div
          v-for="item in effectiveFlowNodes"
          :key="item.type"
          class="flex cursor-grab flex-col items-center rounded-lg px-1 py-1.5 transition-colors hover:bg-[var(--wf-primary-light,#e6f4ff)] active:cursor-grabbing"
          @mousedown="handleDragInNode(item)"
        >
          <div
            class="flex size-[34px] items-center justify-center rounded-lg text-lg dark:bg-white/10"
            :class="iconBg[item.type]"
          >
            <component :is="item.icon" v-if="item.icon" />
          </div>
          <span
            class="mt-1 max-w-[68px] text-center text-xs leading-tight break-words text-[var(--wf-text-regular,#666)]"
          >
            {{ item.label }}
          </span>
        </div>
      </div>
      <template v-if="effectiveGatewayNodes.length > 0">
        <div class="mx-2 my-2 h-px bg-[var(--wf-border-light,#f0f0f0)]"></div>
        <div
          class="pt-1.5 pb-1 text-center text-xs font-semibold tracking-widest text-[var(--wf-text-primary,#333)]"
        >
          网关
        </div>
        <div class="flex flex-col gap-0.5">
          <div
            v-for="item in effectiveGatewayNodes"
            :key="item.type"
            class="flex cursor-grab flex-col items-center rounded-lg px-1 py-1.5 transition-colors hover:bg-[var(--wf-primary-light,#e6f4ff)] active:cursor-grabbing"
            @mousedown="handleDragInNode(item)"
          >
            <div
              class="flex size-[34px] items-center justify-center rounded-lg text-lg dark:bg-white/10"
              :class="iconBg[item.type]"
            >
              <component :is="item.icon" v-if="item.icon" />
            </div>
            <span
              class="mt-1 max-w-[68px] text-center text-xs leading-tight break-words text-[var(--wf-text-regular,#666)]"
            >
              {{ item.label }}
            </span>
          </div>
        </div>
      </template>
    </div>
  </div>
</template>
