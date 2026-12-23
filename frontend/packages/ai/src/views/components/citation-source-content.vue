<script setup lang="ts">
/**
 * 原文查看内容区（PC 共享）：复用系统文档预览组件 DocumentPreview 展示 PDF / Office 等整篇原文，
 * 文本类按 [startPosition, endPosition) 做区间高亮；PDF 引用定位（带 page）时切换到单页查看器
 * 跳到目标页并画命中框。字节读取与下载均由各端注入，组件不感知接口形态。
 */
import type { HighlightSegment } from '@mud/core/ai';

import type { SourceChunkFocus } from './source-focus';

import { computed, onBeforeUnmount, ref, watch } from 'vue';

import {
  buildTextRangeSegments,
  isTextLikeFileName,
  resolvePdfPageNumber,
} from '@mud/core/ai';
import { DocumentPreview } from '@mud/ui/business/document-preview';
import { Alert, Button, message, Spin, Tag } from 'antdv-next';

import PdfPageViewer from './pdf-page-viewer.vue';

defineOptions({ name: 'AiCitationSourceContent' });
const props = defineProps<{
  /** 下载实现（一般由平台注入）；缺省时隐藏下载按钮 */
  download?: () => Promise<void>;
  fileName: string;
  focus?: null | SourceChunkFocus;
  /** 读取原文二进制；由各端平台能力注入 */
  loadBlob: () => Promise<Blob>;
  /** 文档切换标识（如 knowledgeId:documentId）：同文件名不同文档也要重新加载 */
  resetKey?: null | number | string;
}>();

type ContentMode = 'pdf-focus' | 'preview' | 'text';

const contentMode = computed<ContentMode>(() => {
  if (isTextLikeFileName(props.fileName)) {
    return 'text';
  }
  if (
    props.fileName.toLowerCase().endsWith('.pdf') &&
    props.focus?.page != null
  ) {
    return 'pdf-focus';
  }
  return 'preview';
});

const previewDocumentId = computed(() =>
  String(props.resetKey ?? props.fileName ?? 'document'),
);
const previewKey = computed(
  () => `${previewDocumentId.value}:${props.fileName}:${contentMode.value}`,
);

const loading = ref(false);
const error = ref('');
const rawText = ref('');
const textSegments = ref<HighlightSegment[]>([]);
const previewUrl = ref('');
const pdfFailed = ref(false);
const totalPages = ref(0);
const currentPage = ref(1);
const downloading = ref(false);
let generation = 0;

const rangeHint = computed(() => {
  const { startPosition } = props.focus ?? {};
  if (startPosition == null || contentMode.value !== 'text') {
    return '';
  }
  return `区间 ${startPosition}–${props.focus?.endPosition ?? '-'}`;
});

const pageHint = computed(() => {
  const page = props.focus?.page;
  return page && contentMode.value === 'pdf-focus'
    ? `已定位到第 ${page} 页`
    : '';
});

/** 仅在目标页存在且坐标有效时下发定位点；非目标页不画框 */
const pdfFocusPoint = computed(() => {
  const { left, page, top } = props.focus ?? {};
  if (
    !page ||
    page !== currentPage.value ||
    typeof top !== 'number' ||
    typeof left !== 'number' ||
    !Number.isFinite(top) ||
    !Number.isFinite(left)
  ) {
    return null;
  }
  return { left, top };
});

function resetLocal() {
  error.value = '';
  rawText.value = '';
  textSegments.value = [];
  pdfFailed.value = false;
  totalPages.value = 0;
  currentPage.value = 1;
  if (previewUrl.value) {
    URL.revokeObjectURL(previewUrl.value);
    previewUrl.value = '';
  }
}

/** 仅 text / pdf-focus 需要本地拉取字节；preview 模式由 DocumentPreview 自行加载 */
async function load() {
  const current = ++generation;
  resetLocal();
  loading.value = false;
  const mode = contentMode.value;
  if (mode === 'preview') {
    return;
  }
  loading.value = true;
  try {
    const blob = await props.loadBlob();
    if (current !== generation) {
      return;
    }
    if (mode === 'text') {
      rawText.value = await blob.text();
      if (current !== generation) {
        return;
      }
      textSegments.value = buildTextRangeSegments(
        rawText.value,
        props.focus?.startPosition,
        props.focus?.endPosition,
      );
      return;
    }
    previewUrl.value = URL.createObjectURL(blob);
    currentPage.value = resolvePdfPageNumber(props.focus?.page) ?? 1;
  } catch (caught) {
    if (current === generation) {
      error.value =
        caught instanceof Error ? caught.message : '原文加载失败，请稍后重试';
    }
  } finally {
    if (current === generation) {
      loading.value = false;
    }
  }
}

/** 已加载后的定位变化：文本重算区间高亮，PDF 跳到目标页，不重复读取字节 */
function applyFocus() {
  if (contentMode.value === 'text') {
    textSegments.value = buildTextRangeSegments(
      rawText.value,
      props.focus?.startPosition,
      props.focus?.endPosition,
    );
    return;
  }
  if (contentMode.value === 'pdf-focus') {
    const page = resolvePdfPageNumber(props.focus?.page);
    if (page) {
      currentPage.value = page;
    }
  }
}

async function handleDownload() {
  if (!props.download) {
    return;
  }
  downloading.value = true;
  try {
    await props.download();
  } catch (caught) {
    message.error(caught instanceof Error ? caught.message : '原文下载失败');
  } finally {
    downloading.value = false;
  }
}

function handlePdfReady(pages: number) {
  pdfFailed.value = false;
  totalPages.value = pages;
}

function turnPage(delta: number) {
  const next = currentPage.value + delta;
  if (next < 1 || (totalPages.value > 0 && next > totalPages.value)) {
    return;
  }
  currentPage.value = next;
}

watch(
  () => [props.resetKey, props.fileName, contentMode.value] as const,
  () => {
    void load();
  },
  { immediate: true },
);

watch(
  () => props.focus,
  () => applyFocus(),
  { deep: true },
);

onBeforeUnmount(() => {
  generation++;
  if (previewUrl.value) {
    URL.revokeObjectURL(previewUrl.value);
    previewUrl.value = '';
  }
});
</script>

<template>
  <div class="flex h-[62vh] min-h-0 flex-1 flex-col gap-3">
    <div
      v-if="rangeHint || pageHint || download"
      class="flex shrink-0 flex-wrap items-center gap-2"
    >
      <Tag v-if="rangeHint" color="blue">{{ rangeHint }}</Tag>
      <span v-if="pageHint" class="text-muted-foreground text-xs">
        {{ pageHint }}
      </span>
      <div class="flex-1" />
      <Button
        v-if="download"
        :loading="downloading"
        size="small"
        @click="handleDownload"
      >
        下载
      </Button>
    </div>

    <Alert
      v-if="error"
      class="shrink-0"
      :message="error"
      type="error"
      show-icon
    />

    <Spin
      v-if="contentMode === 'text'"
      class="min-h-0 flex-1"
      :classes="{ container: 'h-full min-h-0' }"
      :spinning="loading"
    >
      <div
        class="h-full overflow-auto rounded-md border p-4 text-sm leading-7 whitespace-pre-wrap"
      >
        <template v-for="(segment, index) in textSegments" :key="index">
          <mark
            v-if="segment.highlight"
            class="bg-amber-200 text-inherit dark:bg-amber-500/40 dark:text-amber-50"
            >{{ segment.text }}</mark
          >
          <template v-else>{{ segment.text }}</template>
        </template>
      </div>
    </Spin>

    <!-- PDF 引用定位：单页跳页 + 命中框（FR-2.14） -->
    <div
      v-else-if="contentMode === 'pdf-focus'"
      class="flex min-h-0 flex-1 flex-col gap-3"
    >
      <div class="min-h-0 flex-1 overflow-auto">
        <Spin :spinning="loading">
          <Alert
            v-if="pdfFailed"
            class="mb-3"
            message="PDF 渲染失败，可下载后本地查看"
            type="error"
            show-icon
          />
          <PdfPageViewer
            v-else-if="previewUrl"
            :focus-point="pdfFocusPoint"
            :page-number="currentPage"
            :src="previewUrl"
            @failed="pdfFailed = true"
            @ready="handlePdfReady"
          />
        </Spin>
      </div>
      <div
        v-if="!pdfFailed"
        class="flex shrink-0 items-center justify-center gap-3 text-xs"
      >
        <Button size="small" :disabled="currentPage <= 1" @click="turnPage(-1)">
          上一页
        </Button>
        <span class="text-muted-foreground">
          第 {{ currentPage }} / {{ totalPages || '-' }} 页
        </span>
        <Button
          size="small"
          :disabled="totalPages > 0 && currentPage >= totalPages"
          @click="turnPage(1)"
        >
          下一页
        </Button>
      </div>
    </div>

    <!-- 普通原文浏览：复用系统文档预览组件（PDF 连续多页、docx/xlsx/pptx/文本/异常态） -->
    <div v-else class="min-h-0 flex-1 overflow-hidden rounded-md border">
      <DocumentPreview
        :key="previewKey"
        :document-id="previewDocumentId"
        :file-name="fileName"
        :load-blob="loadBlob"
      />
    </div>
  </div>
</template>
