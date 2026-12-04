<script setup lang="ts">
import { documentApi } from '@/api/document';
import { DocumentPreview } from '@mud/ui/business/document-preview';

defineOptions({ name: 'OfficePreview' });

defineProps<{
  documentId?: string;
  fileName?: string;
  fileSize?: number | string;
  fileSuffix?: string;
  password?: null | string;
  recycled?: boolean;
  shareCode?: string;
}>();
</script>

<template>
  <DocumentPreview v-bind="$props" :api="documentApi" />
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
