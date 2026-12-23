<script setup lang="ts">
/**
 * PDF 单页定位查看器：仅用于引用定位场景（跳到 page 并按 top/left 画命中框）。
 * 普通原文浏览由 @mud/documents 的系统预览组件承接，不在此重复实现整篇阅读。
 */
import type { PDFDocumentProxy } from 'pdfjs-dist';

import { computed, onBeforeUnmount, ref, watch } from 'vue';

import { Spin } from 'antdv-next';

import { resolvePdfMarkerStyle } from './pdf-marker';

const props = defineProps<{
  /**
   * 页内命中坐标（pt，左上原点 y 向下）；为空或非目标页时不画框。
   * PDF 用户空间原点在左下、y 向上，绘制前需翻转纵坐标。
   */
  focusPoint?: null | { left: number; top: number };
  /** 目标页码（1 基）；由父组件按引用 page 归一化后传入 */
  pageNumber: number;
  /** 原文二进制地址（objectURL / http 地址均可） */
  src: string;
}>();
const emit = defineEmits<{
  failed: [];
  ready: [totalPages: number];
}>();

const RENDER_SCALE = 1.5;

const canvasRef = ref<HTMLCanvasElement | null>(null);
const loading = ref(false);
const pageHeightPt = ref(0);
/** 加载代次：快速翻页 / 关闭时让过期的渲染结果失效 */
let generation = 0;
let loadedSrc = '';
let loadingTask: null | ReturnType<
  (typeof import('pdfjs-dist'))['getDocument']
> = null;
let pdfjsModule: null | Promise<typeof import('pdfjs-dist')> = null;

const markerStyle = computed(() =>
  resolvePdfMarkerStyle(pageHeightPt.value, RENDER_SCALE, props.focusPoint),
);

function releaseDocument() {
  loadedSrc = '';
  if (loadingTask) {
    void loadingTask.destroy();
    loadingTask = null;
  }
}

function ensurePdfjs() {
  if (!pdfjsModule) {
    pdfjsModule = (async () => {
      const pdfjs = await import('pdfjs-dist');
      const worker = await import('pdfjs-dist/build/pdf.worker.min.mjs?url');
      pdfjs.GlobalWorkerOptions.workerSrc = worker.default;
      return pdfjs;
    })();
  }
  return pdfjsModule;
}

async function loadDocument(src: string): Promise<PDFDocumentProxy> {
  if (loadingTask && loadedSrc === src) {
    return loadingTask.promise as Promise<PDFDocumentProxy>;
  }
  releaseDocument();
  const pdfjs = await ensurePdfjs();
  const task = pdfjs.getDocument({ url: src });
  if (src === props.src) {
    loadedSrc = src;
    loadingTask = task;
  }
  return task.promise as Promise<PDFDocumentProxy>;
}

async function renderPage(pageNumber: number) {
  const canvas = canvasRef.value;
  if (!canvas || !props.src) {
    return;
  }
  const src = props.src;
  const current = ++generation;
  loading.value = true;
  try {
    const pdf = await loadDocument(src);
    if (current !== generation || src !== props.src) {
      return;
    }
    const page = await pdf.getPage(pageNumber);
    if (current !== generation || src !== props.src) {
      return;
    }
    const viewport = page.getViewport({ scale: RENDER_SCALE });
    pageHeightPt.value = page.getViewport({ scale: 1 }).height;
    canvas.width = Math.floor(viewport.width);
    canvas.height = Math.floor(viewport.height);
    if (!canvas.getContext('2d')) {
      emit('failed');
      return;
    }
    await page.render({ canvas, viewport }).promise;
    if (current === generation && src === props.src) {
      emit('ready', pdf.numPages);
    }
  } catch {
    if (current === generation) {
      emit('failed');
    }
  } finally {
    if (current === generation) {
      loading.value = false;
    }
  }
}

// immediate 首次触发时 canvasRef 仍为 null（setup 阶段未挂载），把 canvasRef 纳入监听，
// 模板 ref 在挂载后赋值会再次触发本监听，保证首帧必定渲染。
watch(
  () => [props.src, props.pageNumber, canvasRef.value] as const,
  () => {
    void renderPage(props.pageNumber);
  },
  { immediate: true },
);

onBeforeUnmount(() => {
  generation++;
  releaseDocument();
});
</script>

<template>
  <div class="flex flex-col items-center gap-3">
    <Spin :spinning="loading" size="large">
      <div class="relative inline-block">
        <canvas ref="canvasRef" class="max-w-full bg-white shadow-sm" />
        <div
          v-if="markerStyle && !loading"
          class="pointer-events-none absolute rounded-sm border-2 border-amber-400 bg-amber-300/20"
          :style="markerStyle"
        />
      </div>
    </Spin>
    <div v-if="!loading" class="text-muted-foreground text-xs">
      PDF 为画布渲染预览，命中位置以黄色框标注
    </div>
  </div>
</template>
