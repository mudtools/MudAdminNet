<script setup lang="ts">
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

/** 预览目标的最小结构：列表文档与回收站条目共用同一预览壳。 */
export interface DocumentPreviewTarget {
  fileSize?: null | number | string;
  fileSuffix?: string;
  id: string;
  name: string;
}

interface DocumentPreviewPayload {
  canDownload?: boolean;
  document?: DocumentPreviewTarget;
  /** 回收站预览：下载走回收站端点 */
  recycled?: boolean;
  /** 标题 i18n 键，默认列表预览 */
  titleKey?: string;
}

const current = shallowRef<DocumentPreviewTarget | null>(null);
const canDownloadCurrent = ref(false);
const recycledCurrent = ref(false);
const titleKey = ref('pages.document.list.previewTitle');
const fallbackTitleKey = ref('pages.document.list.previewTitle');

/** 标题栏展示的文件名与「类型 · 体积」摘要 */
const header = computed(() =>
  current.value
    ? documentPreviewHeaderInfo(
        documentDownloadName(
          current.value.name,
          current.value.fileSuffix ?? '',
        ),
        current.value.fileSuffix ?? '',
        current.value.fileSize ?? undefined,
      )
    : { fileName: '', meta: '' },
);

const { download, downloading } = useDocumentDownload({
  api: documentApi,
  documentId: () => current.value?.id,
  fileName: () => header.value.fileName,
  fileSuffix: () => current.value?.fileSuffix,
  notifyError: (text) => message.error(text),
  recycled: () => recycledCurrent.value,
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
    recycledCurrent.value = payload.recycled ?? false;
    titleKey.value = payload.titleKey ?? 'pages.document.list.previewTitle';
    fallbackTitleKey.value = recycledCurrent.value
      ? 'pages.document.recycle.previewFallback'
      : 'pages.document.list.previewTitle';
    return null;
  },
  onClosed() {
    current.value = null;
    recycledCurrent.value = false;
  },
});
</script>

<template>
  <BasicModal :title="$t(titleKey)">
    <template #title>
      <span class="text-muted-foreground shrink-0 text-xs">
        {{ $t(titleKey) }}
      </span>
      <span class="bg-border h-4 w-px shrink-0"></span>
      <span
        class="min-w-0 truncate text-sm font-medium"
        :title="header.fileName"
      >
        {{ header.fileName || $t(fallbackTitleKey) }}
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
      :file-size="current.fileSize ?? undefined"
      :file-suffix="current.fileSuffix"
      :recycled="recycledCurrent"
    />
  </BasicModal>
</template>
