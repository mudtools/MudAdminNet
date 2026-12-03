<script setup lang="ts">
import type { DocumentRecycleItem } from '@/api/document/model';

import { shallowRef } from 'vue';

import { useVbenModal } from '@/components';
import OfficePreview from '@/components/office-preview/index.vue';
import { documentDownloadName } from '@/views/document/shared';

interface RecyclePreviewPayload {
  document?: DocumentRecycleItem;
}

const current = shallowRef<DocumentRecycleItem | null>(null);

const [BasicModal, modalApi] = useVbenModal({
  contentClass: 'document-preview-content',
  width: 1080,
  footer: false,
  onOpenChange(isOpen) {
    if (!isOpen) {
      return null;
    }
    current.value = modalApi.getData<RecyclePreviewPayload>().document ?? null;
    return null;
  },
  onClosed() {
    current.value = null;
  },
});
</script>

<template>
  <BasicModal title="回收站文档预览">
    <OfficePreview
      v-if="current"
      :document-id="current.id"
      :file-name="documentDownloadName(current.name, current.fileSuffix)"
      :file-size="current.fileSize"
      :file-suffix="current.fileSuffix"
      recycled
    />
  </BasicModal>
</template>
