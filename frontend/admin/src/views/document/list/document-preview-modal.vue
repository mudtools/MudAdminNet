<script setup lang="ts">
import type { DocumentItem } from '@/api/document/model';

import { computed, ref, shallowRef } from 'vue';

import { documentApi } from '@/api/document';
import { useVbenModal } from '@/components';
import OfficePreview from '@/components/office-preview/index.vue';
import { downloadFileFromBlob } from '@/utils/download';
import {
  documentDownloadName,
  documentPreviewHeaderInfo,
} from '@/views/document/shared';
import { DownloadOutlined } from '@antdv-next/icons';
import { useDocumentDownload } from '@mud/documents/preview';
import { Button, message, Tooltip } from 'antdv-next';

interface DocumentPreviewPayload {
  canDownload?: boolean;
  document?: DocumentItem;
}

const current = shallowRef<DocumentItem | null>(null);
const canDownloadCurrent = ref(false);

/** 标题栏展示的文件名与「类型 · 体积」摘要 */
const header = computed(() =>
  current.value
    ? documentPreviewHeaderInfo(
        documentDownloadName(current.value.name, current.value.fileSuffix),
        current.value.fileSuffix,
        current.value.fileSize,
      )
    : { fileName: '', meta: '' },
);

const { download, downloading } = useDocumentDownload({
  api: documentApi,
  documentId: () => current.value?.id,
  fileName: () => header.value.fileName,
  fileSuffix: () => current.value?.fileSuffix,
  notifyError: (text) => message.error(text),
  save: (blob, name) => downloadFileFromBlob({ fileName: name, source: blob }),
});

const [BasicModal, modalApi] = useVbenModal({
  contentClass: 'document-preview-content',
  width: 1080,
  footer: false,
  onOpenChange(isOpen) {
    if (!isOpen) {
      return null;
    }
    const payload = modalApi.getData<DocumentPreviewPayload>();
    current.value = payload.document ?? null;
    // 未传权限位时保持旧行为（按已获预览权限展示下载），列表会显式传入计算结果。
    canDownloadCurrent.value = payload.canDownload ?? true;
    return null;
  },
  onClosed() {
    current.value = null;
  },
});
</script>

<template>
  <BasicModal :title="$t('pages.document.list.previewTitle')">
    <template #title>
      <span class="text-muted-foreground shrink-0 text-xs">
        {{ $t('pages.document.list.previewTitle') }}
      </span>
      <span class="bg-border h-4 w-px shrink-0"></span>
      <span
        class="min-w-0 truncate text-sm font-medium"
        :title="header.fileName"
      >
        {{ header.fileName || $t('pages.document.list.previewTitle') }}
      </span>
      <span v-if="header.meta" class="text-muted-foreground shrink-0 text-xs">
        {{ header.meta }}
      </span>
    </template>
    <template #header-extra>
      <Tooltip v-if="canDownloadCurrent" :title="$t('pages.common.download')">
        <Button
          :aria-label="$t('pages.common.download')"
          class="flex-center ml-3 size-6 rounded-full"
          :disabled="!current"
          :loading="downloading"
          size="small"
          type="text"
          @click="download"
          @pointerdown.stop
        >
          <DownloadOutlined v-if="!downloading" class="size-3.5" />
        </Button>
      </Tooltip>
    </template>
    <OfficePreview
      v-if="current"
      :document-id="current.id"
      :file-name="header.fileName"
      :file-size="current.fileSize"
      :file-suffix="current.fileSuffix"
    />
  </BasicModal>
</template>
