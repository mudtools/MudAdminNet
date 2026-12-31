<script setup lang="ts">
import type { Component } from 'vue';

import type { DocumentApi } from '../api/index.js';

import {
  computed,
  defineAsyncComponent,
  onErrorCaptured,
  ref,
  watch,
} from 'vue';

import { DEFAULT_PREVIEW_MAX_BYTES } from '@mud/foundation/document';

import {
  isDocumentPreviewTooLarge,
  resolveDocumentPreviewKind,
} from './preview-kind.js';
import { useDocumentBlob } from './use-document-blob.js';

const props = withDefaults(
  defineProps<{
    api?: DocumentApi;
    documentId?: string;
    fileName?: string;
    fileSize?: null | number | string;
    fileSuffix?: string;
    /** 自定义原文读取函数；用于知识库等非文档中心内容接口 */
    loadBlob?: () => Promise<Blob>;
    password?: null | string;
    recycled?: boolean;
    shareCode?: string;
  }>(),
  { recycled: false },
);

const emit = defineEmits<{ error: [message: string] }>();
const DocxRenderer = defineAsyncComponent(() => import('./renderers/docx.vue'));
const ExcelRenderer = defineAsyncComponent(
  () => import('./renderers/excel.vue'),
);
const ImageRenderer = defineAsyncComponent(
  () => import('./renderers/image.vue'),
);
const PdfRenderer = defineAsyncComponent(() => import('./renderers/pdf.vue'));
const PptxRenderer = defineAsyncComponent(() => import('./renderers/pptx.vue'));
const TextRenderer = defineAsyncComponent(() => import('./renderers/text.vue'));

const renderError = ref('');

const previewKind = computed(() =>
  resolveDocumentPreviewKind(props.fileName, props.fileSuffix),
);

const supported = computed(
  () =>
    previewKind.value !== 'unsupported' && previewKind.value !== 'legacy-excel',
);
const tooLarge = computed(() => isDocumentPreviewTooLarge(props.fileSize));
const enabled = computed(() => supported.value && !tooLarge.value);

const renderer = computed<Component | undefined>(() => {
  switch (previewKind.value) {
    case 'docx': {
      return DocxRenderer;
    }
    case 'excel': {
      return ExcelRenderer;
    }
    case 'image': {
      return ImageRenderer;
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
  load: loadBlob,
  loading,
  objectUrl,
} = useDocumentBlob({
  api: computed(() => props.api),
  documentId: () => props.documentId,
  enabled,
  loadBlob: computed(() => props.loadBlob),
  password: () => props.password,
  recycled: () => props.recycled,
  shareCode: () => props.shareCode,
});

async function load() {
  renderError.value = '';
  await loadBlob();
}

function handleRendererError(message: string) {
  renderError.value = message;
  emit('error', message);
}

const status = computed(() => {
  if (previewKind.value === 'legacy-excel') {
    return 'legacy-excel' as const;
  }
  if (previewKind.value === 'unsupported') {
    return 'unsupported' as const;
  }
  if (tooLarge.value) {
    return 'too-large' as const;
  }
  if (blobError.value || renderError.value) {
    return 'error' as const;
  }
  if (loading.value) {
    return 'loading' as const;
  }
  return objectUrl.value ? ('ready' as const) : ('empty' as const);
});

const statusMessage = computed(() => {
  switch (status.value) {
    case 'error': {
      return blobError.value || renderError.value;
    }
    case 'legacy-excel': {
      return '暂不支持在线预览 .xls 文件，请转换为 .xlsx 后重试，或下载后查看。';
    }
    case 'too-large': {
      return `文件超过 ${DEFAULT_PREVIEW_MAX_BYTES / (1024 * 1024)} MiB 预览阈值，请下载后查看。`;
    }
    case 'unsupported': {
      return '暂不支持在线预览，请下载后查看。';
    }
    default: {
      return '';
    }
  }
});

watch(
  [
    () => props.documentId,
    () => props.shareCode,
    () => props.password,
    () => props.recycled,
    () => props.fileName,
    () => props.fileSuffix,
  ],
  () => {
    renderError.value = '';
  },
);

onErrorCaptured((error) => {
  handleRendererError(error instanceof Error ? error.message : '文档渲染失败');
  return false;
});

defineExpose({ load, status, statusMessage });
</script>

<template>
  <div class="flex h-full min-h-0 flex-col gap-3">
    <component
      :is="renderer"
      v-if="status === 'ready' && objectUrl && renderer"
      :file-name="fileName ?? ''"
      :src="objectUrl"
      @error="handleRendererError"
    />
    <div
      v-else-if="status === 'empty'"
      class="py-12 text-center text-sm text-gray-500"
    >
      暂无预览内容
    </div>
  </div>
</template>
