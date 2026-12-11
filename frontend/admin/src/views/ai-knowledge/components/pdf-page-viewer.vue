<script setup lang="ts">
/**
 * PDF 单页渲染器（PRD-20 F5.2 / PRD-25 §4.6.2）：pdfjs-dist 懒加载（动态 import，避免首屏膨胀），
 * 只渲染目标页并支持翻页；命中坐标按 Page + Top/Left 在页内画定位框。
 */
import type { PDFDocumentProxy } from 'pdfjs-dist';

import { onBeforeUnmount, ref, watch } from 'vue';

import { useI18n } from '@mud/ui/locales';
import { Spin } from 'antdv-next';

import { resolvePdfMarkerStyle } from './pdf-marker';

const props = defineProps<{
  /**
   * 页内命中坐标（pt，左上原点 y 向下）；为空或非目标页时不画框。
   * PDF 用户空间原点在左下、y 向上，绘制前需翻转纵坐标。
   */
  focusPoint?: null | { left: number; top: number };
  /** 目标页码（1 基）；由父组件按 chunk.Page 归一化后传入 */
  pageNumber: number;
  /** 原文二进制地址（objectURL / http 地址均可） */
  src: string;
}>();
const emit = defineEmits<{
  failed: [];
  ready: [totalPages: number];
}>();

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

const canvasRef = ref<HTMLCanvasElement | null>(null);
const markerStyle = ref<null | {
  height: string;
  left: string;
  top: string;
  width: string;
}>(null);
const loading = ref(false);
/** 加载代次：快速翻页 / 关闭时让过期的渲染结果失效 */
let generation = 0;
let document: null | PDFDocumentProxy = null;
let loadingDocument: null | Promise<PDFDocumentProxy> = null;

async function loadDocument(): Promise<PDFDocumentProxy> {
  if (document) {
    return document;
  }
  if (!loadingDocument) {
    loadingDocument = (async () => {
      const pdfjs = await import('pdfjs-dist');
      const worker = await import('pdfjs-dist/build/pdf.worker.min.mjs?url');
      pdfjs.GlobalWorkerOptions.workerSrc = worker.default;
      return (await pdfjs.getDocument({ url: props.src })
        .promise) as PDFDocumentProxy;
    })().catch((caught: unknown) => {
      loadingDocument = null;
      throw caught;
    });
  }
  return loadingDocument;
}

async function renderPage(pageNumber: number) {
  if (!canvasRef.value) {
    return;
  }
  const current = ++generation;
  loading.value = true;
  try {
    const pdf = await loadDocument();
    const page = await pdf.getPage(pageNumber);
    if (current !== generation) {
      return;
    }
    const viewport = page.getViewport({ scale: 1.5 });
    markerStyle.value = resolvePdfMarkerStyle(
      page.getViewport({ scale: 1 }).height,
      viewport.scale,
      props.focusPoint,
    );
    const canvas = canvasRef.value;
    canvas.width = Math.floor(viewport.width);
    canvas.height = Math.floor(viewport.height);
    const context = canvas.getContext('2d');
    if (!context) {
      emit('failed');
      return;
    }
    await page.render({ canvas, viewport }).promise;
    if (current === generation) {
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

watch(
  () => [props.src, props.pageNumber],
  () => {
    markerStyle.value = null;
    void renderPage(props.pageNumber);
  },
  { immediate: true },
);

onBeforeUnmount(() => {
  generation++;
  document?.destroy();
  document = null;
  loadingDocument = null;
});
</script>

<template>
  <div class="flex flex-col items-center gap-3">
    <Spin :spinning="loading" size="large">
      <div class="relative inline-block">
        <canvas ref="canvasRef" class="max-w-full shadow-sm" />
        <div
          v-if="markerStyle"
          class="pointer-events-none absolute rounded-sm border-2 border-amber-400 bg-amber-300/20"
          :style="markerStyle"
        />
      </div>
    </Spin>
    <div v-if="!loading" class="text-muted-foreground text-xs">
      {{ t('pages.ai.knowledge.sourceViewPdfCanvasHint') }}
    </div>
  </div>
</template>
