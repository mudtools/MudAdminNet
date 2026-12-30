<script setup lang="ts">
import type { DocumentItem, DocumentScope } from '@mud/contracts/document';

import { computed, ref } from 'vue';

import { ReloadOutlined, UploadOutlined } from '@antdv-next/icons';
import { DictEnum } from '@mud/foundation';
import { formatFileSize } from '@mud/foundation/document';
import { DataTable, DictTag, Page, SearchForm } from '@mud/ui/business';
import { useMudI18n } from '@mud/ui/locales';
import { Button, Input, message, Modal, Select, Tag } from 'antdv-next';

import DocumentPreviewModal from './document-preview-modal.vue';
import DocumentRowActions from './document-row-actions.vue';
import DocumentShareModal from './document-share-modal.vue';
import { useDocumentList } from './use-document-list';

const props = withDefaults(
  defineProps<{
    canUpload?: boolean;
    description: string;
    icon?: string;
    scope: DocumentScope;
    title: string;
  }>(),
  { canUpload: true },
);

const {
  categoryOptions,
  columns,
  downloadRow,
  editName,
  editOpen,
  editSubmitting,
  fields,
  formatTime,
  handlePageChange,
  handleReset,
  handleSearch,
  load,
  loading,
  openEdit,
  pageNum,
  pageSize,
  policy,
  policyLoadFailed,
  removeDocument,
  rows,
  statusOptions,
  submitEdit,
  toggleFavorite,
  total,
  uploading,
  uploadCategoryId,
  uploadFile,
  validateFile,
} = useDocumentList(props);

const { t } = useMudI18n();

const previewOpen = ref(false);
const previewRecord = ref<DocumentItem>();
const shareOpen = ref(false);
const shareRecord = ref<DocumentItem>();
const fileInput = ref<HTMLInputElement>();

/** 允许扩展名直接映射到文件选择控件，减少无效选择 */
const accept = computed(() => {
  const extensions = (policy.value?.allowedExtensions ?? []).map((item) =>
    item.startsWith('.') ? item : `.${item}`,
  );
  return extensions.length > 0 ? extensions.join(',') : undefined;
});

function triggerUpload() {
  if (!uploadCategoryId.value) {
    message.warning(t('pages.home.document.browser.categoryRequired'));
    return;
  }
  fileInput.value?.click();
}

async function handleFileChange(event: Event) {
  const input = event.target as HTMLInputElement;
  const file = input.files?.[0];
  // 立即清空以便同一文件可重复选择
  input.value = '';
  if (!file) {
    return;
  }
  const error = validateFile(file);
  if (error) {
    message.warning(error);
    return;
  }
  // 策略不可用仅提示，不阻塞选择（服务端仍会校验）
  if (policyLoadFailed.value) {
    message.warning(t('pages.home.document.browser.strategyUnavailable'));
  }
  await uploadFile(file);
}

function openPreview(record: DocumentItem) {
  previewRecord.value = record;
  previewOpen.value = true;
}

function openShare(record: DocumentItem) {
  shareRecord.value = record;
  shareOpen.value = true;
}
</script>

<template>
  <Page
    :description="description"
    :icon="icon"
    :title="title"
    auto-content-height
    content-class="flex min-h-0 flex-col gap-3"
  >
    <template #extra>
      <div class="flex flex-wrap items-center justify-end gap-2">
        <Select
          v-if="props.canUpload"
          v-model:value="uploadCategoryId"
          class="w-44"
          :options="categoryOptions"
          :placeholder="$t('pages.home.document.browser.uploadToCategory')"
        />
        <Button
          v-if="props.canUpload"
          :loading="uploading"
          type="primary"
          @click="triggerUpload"
        >
          <template #icon><UploadOutlined /></template>
          {{ $t('pages.home.document.browser.uploadDocument') }}
        </Button>
        <Button :loading="loading" @click="load()">
          <template #icon><ReloadOutlined /></template>
          {{ $t('pages.common.refresh') }}
        </Button>
        <input
          ref="fileInput"
          class="hidden"
          :accept="accept"
          type="file"
          @change="handleFileChange"
        />
      </div>
    </template>

    <SearchForm
      class="shrink-0"
      :fields="fields"
      :keyword="{
        placeholder: $t('pages.home.document.browser.searchPlaceholder'),
      }"
      @reset="handleReset"
      @submit="handleSearch"
    />

    <div
      class="bg-card flex min-h-0 flex-1 flex-col overflow-hidden rounded-lg p-3"
    >
      <DataTable
        :columns="columns"
        :data-source="rows"
        :empty-text="$t('pages.home.document.browser.empty')"
        :loading="loading"
        :pagination="{
          current: pageNum,
          pageSize,
          showTotal: (value: number) =>
            $t('pages.home.document.browser.total', { count: value }),
          total,
        }"
        :row-key="(record: DocumentItem) => record.id"
        :scroll="{ x: 'max-content' }"
        @change="
          (pagination) =>
            handlePageChange(
              pagination?.current ?? 1,
              pagination?.pageSize ?? 10,
            )
        "
      >
        <template #bodyCell="{ column, record }">
          <template v-if="column.key === 'name'">
            <div class="flex min-w-0 items-center gap-2">
              <Tag>{{
                (record as DocumentItem).fileSuffix?.toUpperCase() || 'FILE'
              }}</Tag>
              <div class="min-w-0">
                <div
                  class="truncate font-medium"
                  :title="(record as DocumentItem).name"
                >
                  {{ (record as DocumentItem).name }}
                </div>
                <div class="text-muted-foreground text-xs">
                  {{ (record as DocumentItem).code }} ·
                  {{
                    (record as DocumentItem).categoryName ||
                    $t('pages.home.document.browser.uncategorized')
                  }}
                </div>
              </div>
            </div>
          </template>
          <template v-else-if="column.key === 'status'">
            <DictTag
              :dicts="statusOptions"
              :dict-type="DictEnum.DOCUMENT_STATUS"
              :value="(record as DocumentItem).status ?? ''"
            />
          </template>
          <template v-else-if="column.key === 'fileSize'">
            {{ formatFileSize((record as DocumentItem).fileSize) }}
          </template>
          <template v-else-if="column.key === 'ownerName'">
            {{ (record as DocumentItem).ownerName || '-' }}
          </template>
          <template v-else-if="column.key === 'updateTime'">
            {{ formatTime((record as DocumentItem).updateTime) }}
          </template>
          <template v-else-if="column.key === 'actions'">
            <DocumentRowActions
              :record="record as DocumentItem"
              @delete="removeDocument(record as DocumentItem)"
              @download="downloadRow(record as DocumentItem)"
              @edit="openEdit(record as DocumentItem)"
              @favorite="toggleFavorite(record as DocumentItem)"
              @preview="openPreview(record as DocumentItem)"
              @share="openShare(record as DocumentItem)"
            />
          </template>
        </template>
      </DataTable>
    </div>

    <DocumentPreviewModal v-model:open="previewOpen" :record="previewRecord" />
    <DocumentShareModal
      v-model:open="shareOpen"
      :policy="policy"
      :record="shareRecord"
    />

    <Modal
      v-model:open="editOpen"
      :confirm-loading="editSubmitting"
      :ok-text="$t('pages.home.document.browser.save')"
      :title="$t('pages.home.document.browser.editTitle')"
      @ok="submitEdit"
    >
      <Input
        v-model:value="editName"
        :maxlength="200"
        :placeholder="$t('pages.home.document.browser.namePlaceholder')"
        show-count
      />
    </Modal>
  </Page>
</template>
