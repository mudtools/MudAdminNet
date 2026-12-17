<script setup lang="ts">
import type { DocumentCategory } from '@/api/document/model';
import type { MenuProps } from 'antdv-next';

import { computed, h, onBeforeUnmount, ref } from 'vue';

import {
  countActiveTasks,
  DOCUMENT_UPLOAD_SCOPE,
  useDocumentUploadStore,
} from '@/stores';
import {
  DownloadOutlined,
  FolderAddOutlined,
  MoreOutlined,
  UploadOutlined,
} from '@antdv-next/icons';
import { Button, Dropdown } from 'antdv-next';

import DocumentUploadModal from '../document-upload-modal.vue';

defineOptions({ name: 'DocumentListToolbar' });

const props = defineProps<{
  batchDownloading: boolean;
  batchMenuItems: MenuProps['items'];
  canAddCategory: boolean;
  canDownload: boolean;
  canEdit: boolean;
  canList: boolean;
  canRemove: boolean;
  canShare: boolean;
  canUpload: boolean;
  categories: DocumentCategory[];
  exporting: boolean;
  getUploadDefaults: () => { categoryId?: string; tagIds?: string[] };
  refresh: () => Promise<unknown> | void;
  selectedCount: number;
  tagOptions: { label: string; value: string }[];
}>();

const emit = defineEmits<{
  batchAction: [key: string];
  createCategory: [];
  export: [];
}>();

const uploadStore = useDocumentUploadStore();
const uploadOpen = ref(false);
const uploadDefaultCategoryId = ref<string>();
const uploadDefaultTagIds = ref<string[]>([]);
/** 当前排队中 / 上传中的任务数：工具栏按钮据此展示后台进度并保持可点击 */
const uploadActiveCount = computed(() =>
  countActiveTasks(uploadStore.tasksOf(DOCUMENT_UPLOAD_SCOPE)),
);

const unsubscribeUploadSettled = uploadStore.onSettled(
  DOCUMENT_UPLOAD_SCOPE,
  () => {
    void props.refresh();
  },
);
onBeforeUnmount(() => unsubscribeUploadSettled());

function openUpload() {
  if (!props.canUpload) {
    return;
  }
  const values = props.getUploadDefaults();
  uploadDefaultCategoryId.value =
    values.categoryId && values.categoryId !== 'ALL'
      ? values.categoryId
      : props.categories[0]?.id;
  uploadDefaultTagIds.value = values.tagIds ?? [];
  uploadOpen.value = true;
}
</script>

<template>
  <div class="contents">
    <DocumentUploadModal
      v-model:open="uploadOpen"
      :categories="categories"
      :default-category-id="uploadDefaultCategoryId"
      :default-tag-ids="uploadDefaultTagIds"
      :tag-options="tagOptions"
    />
    <Button
      v-if="canUpload"
      :icon="h(UploadOutlined)"
      type="primary"
      @click="openUpload"
    >
      {{
        uploadActiveCount > 0
          ? $t('pages.document.list.uploadQueueActive', {
              count: uploadActiveCount,
            })
          : $t('pages.document.list.uploadDocument')
      }}
    </Button>
    <Button
      v-if="canAddCategory"
      :icon="h(FolderAddOutlined)"
      @click="emit('createCategory')"
    >
      {{ $t('pages.document.list.createCategory') }}
    </Button>
    <Button
      v-if="canList"
      :icon="h(DownloadOutlined)"
      :loading="exporting"
      @click="emit('export')"
    >
      {{ $t('pages.document.list.exportList') }}
    </Button>
    <Dropdown
      v-if="canDownload || canShare || canEdit || canRemove"
      :menu="{
        items: batchMenuItems ?? [],
        onClick: (info: { key: number | string }) =>
          emit('batchAction', String(info.key)),
      }"
      :trigger="['click']"
    >
      <Button :icon="h(MoreOutlined)" :loading="batchDownloading">
        {{ $t('pages.document.list.batchOperations') }}
      </Button>
    </Dropdown>
    <span class="text-muted-foreground shrink-0 text-xs">
      {{
        $t('pages.document.list.selectedCount', {
          count: selectedCount,
        })
      }}
    </span>
  </div>
</template>
