<script setup lang="ts">
import type { DocumentPublicShare } from '@/api/document/model';

import { computed, shallowRef } from 'vue';

import { documentApi } from '@/api/document';
import { useVbenModal } from '@/components';
import OfficePreview from '@/components/office-preview/index.vue';
import { downloadFileFromBlob } from '@/utils/download';
import { documentPreviewHeaderInfo } from '@/views/document/shared';
import { DownloadOutlined } from '@antdv-next/icons';
import { useDocumentDownload } from '@mud/documents/preview';
import { Button, message, Tooltip } from 'antdv-next';

interface SharePreviewPayload {
  code: string;
  password: string;
  share?: DocumentPublicShare;
}

const current = shallowRef<DocumentPublicShare | null>(null);
const code = shallowRef('');
const password = shallowRef('');

/** 标题栏展示的文件名与「类型 · 体积」摘要 */
const header = computed(() =>
  current.value
    ? documentPreviewHeaderInfo(
        current.value.fileName,
        current.value.fileSuffix,
        current.value.fileSize,
      )
    : { fileName: '', meta: '' },
);

const { download, downloading } = useDocumentDownload({
  api: documentApi,
  fileName: () => header.value.fileName,
  fileSuffix: () => current.value?.fileSuffix,
  notifyError: (text) => message.error(text),
  password: () => password.value,
  save: (blob, name) => downloadFileFromBlob({ fileName: name, source: blob }),
  shareCode: () => code.value,
});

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
  <BasicModal :title="$t('pages.document.publicShare.previewTitle')">
    <template #title>
      <span class="text-muted-foreground shrink-0 text-xs">
        {{ $t('pages.document.publicShare.previewTitle') }}
      </span>
      <span class="bg-border h-4 w-px shrink-0"></span>
      <span
        class="min-w-0 truncate text-sm font-medium"
        :title="header.fileName"
      >
        {{
          header.fileName || $t('pages.document.publicShare.previewFallback')
        }}
      </span>
      <span v-if="header.meta" class="text-muted-foreground shrink-0 text-xs">
        {{ header.meta }}
      </span>
    </template>
    <template #header-extra>
      <Tooltip :title="$t('pages.common.download')">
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
      :file-name="header.fileName"
      :file-size="current.fileSize"
      :file-suffix="current.fileSuffix"
      :password="password"
      :share-code="code"
    />
  </BasicModal>
</template>
