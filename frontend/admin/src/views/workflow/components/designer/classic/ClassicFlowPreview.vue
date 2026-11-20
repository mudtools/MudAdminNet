<!-- 经典（LogicFlow）只读流程图 -->
<script setup lang="ts">
import type { DefJson, PromptContentVo } from '@/api/workflow/designer/model';

import { computed, nextTick, onMounted, onUnmounted, ref, watch } from 'vue';

import { usePreferences } from '@/core/preferences';
import {
  DownloadOutlined,
  ExpandOutlined,
  ZoomInOutlined,
  ZoomOutOutlined,
} from '@antdv-next/icons';
import { Button, Tooltip } from 'antdv-next';
import { motion } from 'motion-v';

import { setCanvasDark, useCanvasTheme } from './core/canvas-theme';
import { json2LogicFlowJson } from './core/tool';
import { useLogicFlowCanvas } from './core/use-logic-flow-canvas';

defineOptions({ name: 'ClassicFlowPreview' });

const props = defineProps<{ def: DefJson }>();

const { isDark } = usePreferences();
watch(isDark, (value) => setCanvasDark(value), { immediate: true });
const { themeColors } = useCanvasTheme();

const containerRef = ref<HTMLElement>();
const disabled = ref(true);
const logicJson = ref<Record<string, any>>(
  json2LogicFlowJson(props.def) as Record<string, any>,
);

const promptVisible = ref(false);
const promptPosition = ref({ x: 0, y: 0 });
const promptContent = ref<null | PromptContentVo>(null);
let hideTimer: null | ReturnType<typeof setTimeout> = null;

interface LegendItem {
  filled: boolean;
  label: string;
  rgb: string;
}

const legend = computed<LegendItem[]>(() => {
  const [done = '56,161,105', todo = '245,158,11', notDone = '107,114,128'] =
    props.def?.chartStatusColor ?? [];
  return [
    { label: '未完成', rgb: notDone, filled: false },
    { label: '进行中', rgb: todo, filled: true },
    { label: '已完成', rgb: done, filled: true },
  ];
});

function legendStyle(item: LegendItem) {
  return {
    border: `1px solid rgb(${item.rgb})`,
    color: `rgb(${item.rgb})`,
    backgroundColor: item.filled ? `rgba(${item.rgb}, 0.15)` : 'transparent',
  };
}

function initEvent() {
  const { eventCenter } = lf.value.graphModel;
  eventCenter.on('node:click', ({ data, e }: any) => {
    if (hideTimer) {
      clearTimeout(hideTimer);
      hideTimer = null;
    }
    const prompt = data.properties?.promptContent;
    if (!prompt?.info?.length) return;
    promptContent.value = prompt;
    promptPosition.value = {
      x: e?.clientX ?? window.innerWidth / 2,
      y: Math.max(8, (e?.clientY ?? window.innerHeight / 3) - 80),
    };
    promptVisible.value = true;
  });
  eventCenter.on('blank:click', () => {
    hideTimer = setTimeout(() => {
      promptVisible.value = false;
      hideTimer = null;
    }, 50);
  });
}

const { lf, initLogicFlow, zoomViewport, downLoad } = useLogicFlowCanvas({
  props: { showGrid: false },
  containerRef,
  logicJson,
  disabled,
  getBaseInfo: () => {},
  bindEvents: initEvent,
  onReady: () => {},
});

onMounted(() => {
  nextTick(() => initLogicFlow());
});

onUnmounted(() => {
  if (hideTimer) clearTimeout(hideTimer);
  lf.value?.destroy?.();
});
</script>

<template>
  <motion.div
    :initial="{ opacity: 0 }"
    :animate="{ opacity: 1 }"
    :transition="{ duration: 0.5 }"
    class="flex h-[600px] w-full flex-col overflow-hidden rounded-md border border-[var(--wf-border-light,#e4e7ed)] bg-[var(--wf-bg-white,#fff)]"
  >
    <div
      class="flex shrink-0 flex-wrap items-center gap-2 border-b border-[var(--wf-border-light,#e4e7ed)] px-3 py-1.5"
    >
      <div
        v-if="def?.topTextShow"
        class="shrink-0 text-sm font-semibold text-[var(--wf-text-primary,#303133)]"
      >
        {{ def?.topText }}
      </div>
      <div class="hidden flex-1 items-center justify-center gap-1 md:flex">
        <Tooltip v-for="item in legend" :key="item.label" :title="item.label">
          <span
            class="cursor-default rounded px-2 py-0.5 text-xs"
            :style="legendStyle(item)"
          >
            {{ item.label }}
          </span>
        </Tooltip>
      </div>
      <div class="ml-auto flex shrink-0 items-center gap-1">
        <Tooltip title="放大">
          <Button size="small" @click="zoomViewport(true)">
            <template #icon><ZoomInOutlined /></template>
          </Button>
        </Tooltip>
        <Tooltip title="自适应">
          <Button size="small" @click="zoomViewport('fit')">
            <template #icon><ExpandOutlined /></template>
          </Button>
        </Tooltip>
        <Tooltip title="缩小">
          <Button size="small" @click="zoomViewport(false)">
            <template #icon><ZoomOutOutlined /></template>
          </Button>
        </Tooltip>
        <Tooltip title="下载流程图">
          <Button size="small" @click="downLoad()">
            <template #icon><DownloadOutlined /></template>
          </Button>
        </Tooltip>
      </div>
      <div
        class="flex w-full items-center justify-center gap-1 border-t border-[var(--wf-border-lighter,#ebeef5)] pt-1 md:hidden"
      >
        <Tooltip v-for="item in legend" :key="item.label" :title="item.label">
          <span
            class="cursor-default rounded px-2 py-0.5 text-xs"
            :style="legendStyle(item)"
          >
            {{ item.label }}
          </span>
        </Tooltip>
      </div>
    </div>
    <div class="relative min-h-0 flex-1">
      <div ref="containerRef" class="size-full"></div>
      <div
        v-if="promptVisible && promptContent"
        class="fixed z-[1000] max-w-[320px] rounded-md border p-3"
        :style="{
          left: `${promptPosition.x}px`,
          top: `${promptPosition.y}px`,
          backgroundColor: themeColors.tooltipBg,
          borderColor: themeColors.tooltipBorder,
          boxShadow: themeColors.tooltipShadow,
          color: themeColors.tooltipColor,
        }"
      >
        <p
          v-for="(row, i) in promptContent.info"
          :key="i"
          class="m-0 mb-1 text-xs last:mb-0"
        >
          <span class="opacity-60">{{ row.prefix }}</span>
          <span>{{ row.content }}</span>
        </p>
      </div>
      <span
        class="pointer-events-none absolute right-2 bottom-2 text-xs font-bold opacity-40"
      >
        Warm-Flow
      </span>
    </div>
  </motion.div>
</template>
