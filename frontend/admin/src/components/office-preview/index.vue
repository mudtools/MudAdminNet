<script setup lang="ts">
import type { Component } from 'vue';

import {
  computed,
  defineAsyncComponent,
  onErrorCaptured,
  ref,
  watch,
} from 'vue';

import {
  documentDownload,
  documentPublicShareContent,
  documentRecycleDownload,
} from '@/api/document';
import { downloadFileFromBlob } from '@/utils/download';
import { Alert, Button, Spin } from 'antdv-next';

import { useDocumentBlob } from './use-document-blob';

const props = defineProps<{
  documentId?: string;
  fileName?: string;
  fileSize?: number | string;
  fileSuffix?: string;
  password?: null | string;
  recycled?: boolean;
  shareCode?: string;
}>();
const DocxRenderer = defineAsyncComponent(() => import('./renderers/docx.vue'));
const ExcelRenderer = defineAsyncComponent(
  () => import('./renderers/excel.vue'),
);
const PdfRenderer = defineAsyncComponent(() => import('./renderers/pdf.vue'));
const PptxRenderer = defineAsyncComponent(() => import('./renderers/pptx.vue'));
const TextRenderer = defineAsyncComponent(() => import('./renderers/text.vue'));

const MAX_PREVIEW_BYTES = 50 * 1024 * 1024;
const textExtensions = new Set([
  'csv',
  'json',
  'log',
  'markdown',
  'md',
  'txt',
  'xml',
]);

const renderError = ref('');
const downloading = ref(false);

const suffix = computed(() => {
  const value = (props.fileSuffix || props.fileName?.split('.').pop() || '')
    .replace(/^\./, '')
    .toLowerCase();
  return value === 'markdown' ? 'md' : value;
});

const downloadName = computed(() => {
  const name = props.fileName || `document.${suffix.value || 'bin'}`;
  if (!suffix.value || name.toLowerCase().endsWith(`.${suffix.value}`)) {
    return name;
  }
  return `${name}.${suffix.value}`;
});

const previewKind = computed(() => {
  switch (suffix.value) {
    case 'docx': {
      return 'docx';
    }
    case 'pdf': {
      return 'pdf';
    }
    case 'pptx': {
      return 'pptx';
    }
    case 'xls': {
      return 'legacy-excel';
    }
    case 'xlsm':
    case 'xlsx': {
      return 'excel';
    }
    default: {
      return textExtensions.has(suffix.value) ? 'text' : 'unsupported';
    }
  }
});

const supported = computed(
  () =>
    previewKind.value !== 'unsupported' && previewKind.value !== 'legacy-excel',
);
const tooLarge = computed(
  () =>
    props.fileSize !== undefined && Number(props.fileSize) > MAX_PREVIEW_BYTES,
);
const enabled = computed(() => supported.value && !tooLarge.value);

const renderer = computed<Component | undefined>(() => {
  switch (previewKind.value) {
    case 'docx': {
      return DocxRenderer;
    }
    case 'excel': {
      return ExcelRenderer;
    }
    case 'pdf': {
      return PdfRenderer;
    }
    case 'pptx': {
      return PptxRenderer;
    }
    case 'text': {
      return TextRenderer;
    }
    default: {
      return undefined;
    }
  }
});

const {
  error: blobError,
  load,
  loading,
  objectUrl,
} = useDocumentBlob({
  documentId: () => props.documentId,
  enabled,
  password: () => props.password,
  recycled: () => props.recycled,
  shareCode: () => props.shareCode,
});

watch(
  () => [
    props.documentId,
    props.shareCode,
    props.password,
    props.recycled,
    suffix.value,
  ],
  () => {
    renderError.value = '';
  },
);

onErrorCaptured((error) => {
  renderError.value = error instanceof Error ? error.message : '文档渲染失败';
  return false;
});

async function handleDownload() {
  downloading.value = true;
  try {
    const blob = props.shareCode
      ? await documentPublicShareContent({
          code: props.shareCode,
          download: true,
          password: props.password,
        })
      : props.recycled
        ? await documentRecycleDownload(props.documentId as string)
        : await documentDownload(props.documentId as string);
    downloadFileFromBlob({
      fileName: downloadName.value,
      source: blob,
    });
  } catch (caught) {
    renderError.value =
      caught instanceof Error ? caught.message : '文档下载失败';
  } finally {
    downloading.value = false;
  }
}
</script>

<template>
  <div class="flex h-full min-h-0 flex-col gap-3">
    <div class="flex shrink-0 flex-wrap items-center justify-between gap-2">
      <div class="min-w-0">
        <div class="truncate font-medium">{{ fileName || '文档预览' }}</div>
        <div class="text-muted-foreground text-xs">
          {{ suffix ? `.${suffix}` : '未知类型' }}
          <span v-if="fileSize !== undefined"> · {{ fileSize }} 字节</span>
        </div>
      </div>
      <Button :loading="downloading" @click="handleDownload">下载</Button>
    </div>

    <Alert
      v-if="previewKind === 'legacy-excel'"
      class="shrink-0"
      message="暂不支持在线预览 .xls 文件，请转换为 .xlsx 后重试，或下载后查看。"
      type="warning"
      show-icon
    />
    <Alert
      v-else-if="previewKind === 'unsupported'"
      class="shrink-0"
      message="暂不支持在线预览，请下载后查看。"
      type="info"
      show-icon
    />
    <Alert
      v-else-if="tooLarge"
      class="shrink-0"
      message="文件超过 50 MiB 预览阈值，请下载后查看。"
      type="warning"
      show-icon
    />
    <Alert
      v-else-if="blobError || renderError"
      class="shrink-0"
      :message="blobError || renderError"
      type="error"
      show-icon
    />

    <Spin
      v-if="supported && !tooLarge"
      class="min-h-0 flex-1"
      :classes="{ container: 'h-full min-h-0' }"
      :spinning="loading"
    >
      <component
        :is="renderer"
        v-if="objectUrl && renderer"
        :file-name="fileName"
        :src="objectUrl"
        @error="renderError = $event"
      />
      <div
        v-else-if="!loading && !blobError"
        class="text-muted-foreground py-12 text-center text-sm"
      >
        暂无预览内容
      </div>
    </Spin>

    <Button v-if="blobError || renderError" @click="load">重新加载</Button>
  </div>
</template>

<style>
/*
 * 预览弹窗内容区：高度固定为视口的一部分并裁掉溢出，
 * 滚动只交给内部文档渲染器，避免弹窗与文档组件各出现一条滚动条。
 * 由三个预览弹窗通过 useVbenModal 的 contentClass 挂载。
 */
.vben-modal .document-preview-content {
  height: 80vh;
  /* 预留标题栏、弹窗上边距与下留白，避免整个弹窗超出视口再产生外层滚动条 */
  max-height: calc(100vh - 180px);
  overflow: hidden;
}

.vben-modal .document-preview-content > .vben-modal-content {
  height: 100%;
  min-height: 0;
}

.vben-modal.vben-modal-fullscreen .document-preview-content {
  height: 100%;
  max-height: none;
}
</style>
