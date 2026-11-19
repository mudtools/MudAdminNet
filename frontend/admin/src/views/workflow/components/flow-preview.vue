<!-- 流程图预览组件（原生只读画布，替代原 iframe 嵌入） -->
<script setup lang="ts">
import type { DefJson, PromptContentVo } from '@/api/workflow/designer/model';

import { computed, nextTick, onMounted, onUnmounted, ref, watch } from 'vue';

import { queryFlowChart } from '@/api/workflow/designer';
import { usePreferences } from '@/core/preferences';
import {
  DownloadOutlined,
  ExpandOutlined,
  ZoomInOutlined,
  ZoomOutOutlined,
} from '@antdv-next/icons';
import { Button, Spin, Tooltip } from 'antdv-next';
import { motion } from 'motion-v';

import { setCanvasDark, useCanvasTheme } from './designer/core/canvas-theme';
import { json2LogicFlowJson } from './designer/core/tool';
import { useLogicFlowCanvas } from './designer/core/use-logic-flow-canvas';
import { setupMimicNodeView } from './designer/mimic/register';

defineOptions({ name: 'FlowPreview' });

const props = defineProps<{
  /** 流程实例ID */
  instanceId: string;
}>();

setupMimicNodeView();

const { isDark } = usePreferences();
watch(isDark, (v) => setCanvasDark(v), { immediate: true });
const { themeColors } = useCanvasTheme();

const loading = ref(true);
const isEmpty = ref(false);
const defJson = ref<DefJson | null>(null);
const logicJson = ref<Record<string, any>>({});
const disabled = ref(true);
const containerRef = ref<HTMLElement>();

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
    defJson.value?.chartStatusColor ?? [];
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
  // 延迟关闭提示框，避免移动端 blank:click 与 node:click 竞态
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

async function load() {
  loading.value = true;
  isEmpty.value = false;
  promptVisible.value = false;
  try {
    const data = await queryFlowChart(props.instanceId);
    defJson.value = data ?? null;
    if (!data) {
      isEmpty.value = true;
      return;
    }
    logicJson.value = json2LogicFlowJson(data) as Record<string, any>;
    await nextTick();
    // 实例切换时重建画布（模型可能不同，节点注册需重来）
    lf.value?.destroy?.();
    if (containerRef.value) containerRef.value.innerHTML = '';
    initLogicFlow();
  } catch {
    isEmpty.value = true;
  } finally {
    loading.value = false;
  }
}

onMounted(load);
watch(() => props.instanceId, load);
onUnmounted(() => {
  if (hideTimer) clearTimeout(hideTimer);
});
</script>

<template>
  <motion.div
    :initial="{ opacity: 0 }"
    :animate="{ opacity: 1 }"
    :transition="{ duration: 0.5 }"
  >
    <div
      class="flex h-[600px] w-full flex-col overflow-hidden rounded-md border border-[var(--wf-border-light,#e4e7ed)] bg-[var(--wf-bg-white,#fff)]"
    >
      <div
        class="flex shrink-0 flex-wrap items-center gap-2 border-b border-[var(--wf-border-light,#e4e7ed)] px-3 py-1.5"
      >
        <div
          v-if="defJson?.topTextShow"
          class="shrink-0 text-sm font-semibold text-[var(--wf-text-primary,#303133)]"
        >
          {{ defJson?.topText }}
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
          v-if="loading"
          class="absolute inset-0 flex items-center justify-center bg-[var(--wf-bg-white,#fff)]"
        >
          <Spin />
        </div>
        <div
          v-else-if="isEmpty"
          class="absolute inset-0 flex items-center justify-center text-sm opacity-60"
        >
          未加载到流程图数据
        </div>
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
    </div>
  </motion.div>
</template>
