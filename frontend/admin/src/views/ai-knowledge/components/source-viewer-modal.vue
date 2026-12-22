<script setup lang="ts">
/**
 * 召回工作台「查看原文」薄适配器：字节读取与下载留在 admin（接口与工具私有），
 * 预览/定位/分页等视图能力统一复用 @mud/ai 的 CitationSourceViewer，避免第二套实现。
 */
import type { ID } from '@/api/common';
import type { SourceChunkFocus } from '@mud/ai/views';

import { aiKnowledgeDownload } from '@/api/ai/knowledge';
import { downloadFileFromBlob } from '@/utils/download';
import { CitationSourceViewer } from '@mud/ai/views';

defineOptions({ name: 'AiKnowledgeSourceViewerModal' });

const props = defineProps<{
  documentId?: ID | null;
  fileName?: string;
  focus?: null | SourceChunkFocus;
  knowledgeId: ID;
  open: boolean;
}>();
const emit = defineEmits<{ 'update:open': [value: boolean] }>();

async function loadBlob(): Promise<Blob> {
  if (!props.documentId) {
    throw new Error('documentId is required');
  }
  return aiKnowledgeDownload(props.knowledgeId, props.documentId);
}

async function download(): Promise<void> {
  if (!props.documentId) {
    return;
  }
  const blob = await aiKnowledgeDownload(props.knowledgeId, props.documentId);
  downloadFileFromBlob({ fileName: props.fileName, source: blob });
}
</script>

<template>
  <CitationSourceViewer
    :download="download"
    :file-name="fileName ?? ''"
    :focus="focus"
    :load-blob="loadBlob"
    :open="open"
    @update:open="emit('update:open', $event)"
  />
</template>
