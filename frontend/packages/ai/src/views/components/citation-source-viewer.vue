<script setup lang="ts">
import type { HighlightSegment } from '@mud/core/ai';

import type { Component } from 'vue';

/**
 * 引用原文定位查看器（PC 共享）：文本类按 [startPosition, endPosition) 高亮，
 * PDF 跳到 page 页并按 top/left 画命中框，docx/xlsx 走 @vue-office 预览，
 * 其余格式提示下载查看；缺失定位信息时只展示不定位。
 *
 * 字节读取与下载均由各端注入（loadBlob / download），组件不感知接口形态。
 */
import { computed, onBeforeUnmount, ref, shallowRef, watch } from 'vue';

import {
  buildTextRangeSegments,
  isTextLikeFileName,
  resolvePdfPageNumber,
} from '@mud/core/ai';
import { useVbenModal } from '@mud/ui/popup';
import { Alert, Button, Empty, message, Spin, Tag } from 'antdv-next';

import PdfPageViewer from './pdf-page-viewer.vue';

/** 引用/分段定位信息：绝对字符区间 + 页内坐标（均为可选，缺失时只展示不定位） */
export interface SourceChunkFocus {
  endPosition?: null | number;
  page?: null | number;
  startPosition?: null | number;
  /** 页内纵坐标（pt，左上原点 y 向下）；PDF 定位查看器按此画框 */
  top?: null | number;
  /** 页内横坐标（pt） */
  left?: null | number;
}

defineOptions({ name: 'AiCitationSourceViewer' });
const props = defineProps<{
  /** 下载实现（一般由平台注入）；缺省时隐藏下载按钮 */
  download?: () => Promise<void>;
  fileName: string;
  focus?: null | SourceChunkFocus;
  /** 读取原文二进制；由各端平台能力注入 */
  loadBlob: () => Promise<Blob>;
  open: boolean;
}>();
const emit = defineEmits<{ 'update:open': [value: boolean] }>();

const [BasicModal, modalApi] = useVbenModal({
  footer: false,
  onOpenChange(isOpen) {
    if (!isOpen) {
      emit('update:open', false);
    }
  },
  width: 960,
});

watch(
  () => props.open,
  (open) => {
    if (open) {
      modalApi.open();
    } else {
      void modalApi.close();
    }
  },
  { immediate: true },
);

type ViewerKind = 'docx' | 'loading' | 'pdf' | 'text' | 'unsupported' | 'xlsx';

const kind = ref<ViewerKind>('loading');
const loading = ref(false);
const error = ref('');
const textSegments = ref<HighlightSegment[]>([]);
const previewUrl = ref('');
const pdfFailed = ref(false);
const totalPages = ref(0);
const currentPage = ref(1);
const downloading = ref(false);
/** Office 预览组件按需动态加载，避免进入对话首包；shallowRef 避免组件被深度响应化 */
const officeDocx = shallowRef<Component>();
const officeExcel = shallowRef<Component>();

const extension = computed(() => {
  const index = props.fileName.lastIndexOf('.');
  return index < 0 ? '' : props.fileName.slice(index + 1).toLowerCase();
});

const title = computed(() =>
  props.fileName ? `查看原文 · ${props.fileName}` : '查看原文',
);

const rangeHint = computed(() => {
  const { startPosition } = props.focus ?? {};
  if (startPosition == null) {
    return '';
  }
  return `区间 ${startPosition}\u2013${props.focus?.endPosition ?? '-'}`;
});

const pageHint = computed(() => {
  const page = props.focus?.page;
  return page ? `已定位到第 ${page} 页` : '';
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

function reset() {
  kind.value = 'loading';
  error.value = '';
  textSegments.value = [];
  pdfFailed.value = false;
  totalPages.value = 0;
  currentPage.value = 1;
  officeDocx.value = undefined;
  officeExcel.value = undefined;
  revokePreviewUrl();
}

function revokePreviewUrl() {
  if (previewUrl.value) {
    URL.revokeObjectURL(previewUrl.value);
    previewUrl.value = '';
  }
}

async function loadOffice(name: 'docx' | 'xlsx') {
  if (name === 'docx') {
    if (!officeDocx.value) {
      await import('@vue-office/docx/lib/v3/index.css');
      officeDocx.value = (await import('@vue-office/docx')).default;
    }
    return;
  }
  if (!officeExcel.value) {
    await import('@vue-office/excel/lib/v3/index.css');
    officeExcel.value = (await import('@vue-office/excel')).default;
  }
}

async function load() {
  reset();
  loading.value = true;
  try {
    const blob = await props.loadBlob();
    if (isTextLikeFileName(props.fileName)) {
      textSegments.value = buildTextRangeSegments(
        await blob.text(),
        props.focus?.startPosition,
        props.focus?.endPosition,
      );
      kind.value = 'text';
      return;
    }
    const ext = extension.value;
    if (ext === 'pdf' || ext === 'docx' || ext === 'xlsx') {
      previewUrl.value = URL.createObjectURL(blob);
      kind.value = ext;
      if (ext === 'pdf') {
        currentPage.value = resolvePdfPageNumber(props.focus?.page) ?? 1;
        return;
      }
      await loadOffice(ext);
      return;
    }
    kind.value = 'unsupported';
  } catch (caught) {
    error.value =
      caught instanceof Error ? caught.message : '原文加载失败，请稍后重试';
  } finally {
    loading.value = false;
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
  () => [props.open, props.fileName] as const,
  ([open]) => {
    if (!open) {
      reset();
      return;
    }
    void load();
  },
  { immediate: true },
);

onBeforeUnmount(revokePreviewUrl);
</script>

<template>
  <BasicModal :title="title">
    <div class="mb-3 flex flex-wrap items-center gap-2">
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

    <Alert v-if="error" class="mb-3" :message="error" type="error" show-icon />

    <Spin :spinning="loading">
      <!-- 文本类：区间高亮 -->
      <div
        v-if="kind === 'text'"
        class="max-h-[62vh] overflow-auto rounded-md border p-4 text-sm leading-7 whitespace-pre-wrap"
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

      <!-- PDF：跳页渲染 -->
      <div v-else-if="kind === 'pdf'" class="max-h-[62vh] overflow-auto">
        <Alert
          v-if="pdfFailed"
          class="mb-3"
          message="PDF 渲染失败，可下载后本地查看"
          type="error"
          show-icon
        />
        <PdfPageViewer
          v-else
          :focus-point="pdfFocusPoint"
          :page-number="currentPage"
          :src="previewUrl"
          @failed="pdfFailed = true"
          @ready="handlePdfReady"
        />
        <div
          v-if="!pdfFailed"
          class="mt-3 flex items-center justify-center gap-3 text-xs"
        >
          <Button
            size="small"
            :disabled="currentPage <= 1"
            @click="turnPage(-1)"
          >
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

      <!-- docx / xlsx：office 预览 -->
      <div
        v-else-if="kind === 'docx' || kind === 'xlsx'"
        class="h-[62vh] overflow-auto rounded-md border"
      >
        <component
          :is="officeDocx"
          v-if="kind === 'docx' && officeDocx"
          :src="previewUrl"
        />
        <component
          :is="officeExcel"
          v-else-if="kind === 'xlsx' && officeExcel"
          :options="{ showContextmenu: false }"
          :src="previewUrl"
        />
      </div>

      <Empty
        v-else-if="kind === 'unsupported'"
        description="该格式暂不支持在线预览，请下载后查看"
      />
    </Spin>
  </BasicModal>
</template>
