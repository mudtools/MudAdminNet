<script setup lang="ts">
import type { DocumentPublicShare } from '@/api/document/model';

import { shallowRef } from 'vue';

import { useVbenModal } from '@/components';
import OfficePreview from '@/components/office-preview/index.vue';

interface SharePreviewPayload {
  code: string;
  password: string;
  share?: DocumentPublicShare;
}

const current = shallowRef<DocumentPublicShare | null>(null);
const code = shallowRef('');
const password = shallowRef('');

const [BasicModal, modalApi] = useVbenModal({
  contentClass: 'document-preview-content',
  width: 1080,
  footer: false,
  onOpenChange(isOpen) {
    if (!isOpen) {
      return null;
    }
    const data = modalApi.getData<SharePreviewPayload>();
    current.value = data.share ?? null;
    code.value = data.code ?? '';
    password.value = data.password ?? '';
    return null;
  },
  onClosed() {
    current.value = null;
  },
});
</script>

<template>
  <BasicModal title="分享文档预览">
    <OfficePreview
      v-if="current"
      :file-name="current.fileName"
      :file-size="current.fileSize"
      :file-suffix="current.fileSuffix"
      :password="password"
      :share-code="code"
    />
  </BasicModal>
</template>
