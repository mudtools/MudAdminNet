<script setup lang="ts">
import type { DocumentItem } from '@mud/contracts/document';

import { computed } from 'vue';

import { documentApi } from '@/api/document';
import { DownloadOutlined } from '@antdv-next/icons';
import { saveBlobFile, useDocumentDownload } from '@mud/documents/preview';
import { DocumentPreview } from '@mud/ui/business/document-preview';
import { Button, message, Modal, Space } from 'antdv-next';

const props = defineProps<{
  open: boolean;
  record?: DocumentItem;
}>();

const emit = defineEmits<{ 'update:open': [value: boolean] }>();

const canDownload = computed(
  () => props.record?.allowedActions?.includes('download') ?? false,
);

const fileName = computed(() => props.record?.name ?? '');

const { download, downloading } = useDocumentDownload({
  api: documentApi,
  documentId: () => props.record?.id,
  fileName: () => fileName.value,
  fileSuffix: () => props.record?.fileSuffix,
  notifyError: (text) => message.error(text),
  // downloadName 已由 useDocumentDownload 规范化并补全扩展名，直接交给统一保存助手
  save: (blob, name) => saveBlobFile(blob, name),
});

function close() {
  emit('update:open', false);
}
</script>

<template>
  <Modal
    :footer="null"
    :open="open"
    :title="
      record?.name
        ? $t('pages.home.document.preview.title', { name: record.name })
        : $t('pages.home.document.preview.fallbackTitle')
    "
    destroy-on-close
    width="82%"
    @cancel="close"
  >
    <div class="h-[72vh] min-h-0">
      <DocumentPreview
        v-if="record"
        :api="documentApi"
        :document-id="record.id"
        :file-name="record.name"
        :file-size="record.fileSize"
        :file-suffix="record.fileSuffix"
      />
    </div>
    <div class="mt-4 flex justify-end">
      <Space>
        <Button @click="close">
          {{ $t('pages.home.document.preview.close') }}
        </Button>
        <Button
          v-if="canDownload"
          :loading="downloading"
          type="primary"
          @click="download"
        >
          <template #icon><DownloadOutlined /></template>
          {{ $t('pages.common.download') }}
        </Button>
      </Space>
    </div>
  </Modal>
</template>
