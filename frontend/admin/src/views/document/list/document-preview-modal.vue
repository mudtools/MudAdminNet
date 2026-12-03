<script setup lang="ts">
import type { DocumentItem } from '@/api/document/model';

import { shallowRef } from 'vue';

import { useVbenModal } from '@/components';
import OfficePreview from '@/components/office-preview/index.vue';
import { documentDownloadName } from '@/views/document/shared';

interface DocumentPreviewPayload {
  document?: DocumentItem;
}

const current = shallowRef<DocumentItem | null>(null);

const [BasicModal, modalApi] = useVbenModal({
  contentClass: 'document-preview-content',
  width: 1080,
  footer: false,
  onOpenChange(isOpen) {
    if (!isOpen) {
      return null;
    }
    current.value = modalApi.getData<DocumentPreviewPayload>().document ?? null;
    return null;
  },
  onClosed() {
    current.value = null;
  },
});
</script>

<template>
  <BasicModal title="文档预览">
    <OfficePreview
      v-if="current"
      :document-id="current.id"
      :file-name="documentDownloadName(current.name, current.fileSuffix)"
      :file-size="current.fileSize"
      :file-suffix="current.fileSuffix"
    />
  </BasicModal>
</template>
