<script setup lang="ts">
import type {
  AiKnowledgeDocument,
  AiKnowledgeWorkspace,
} from '@/api/ai/knowledge/model';
import type { ID } from '@/api/common';
import type { VxeGridInstance } from 'vxe-table';

import type { DocumentsPanelContext } from './composables/documents-panel-context';
import type { DocumentSearchFormInstance } from './composables/use-document-query';

import {
  computed,
  h,
  onBeforeUnmount,
  provide,
  reactive,
  ref,
  watch,
} from 'vue';

import { aiKnowledgeDocumentExport } from '@/api/ai/knowledge';
import { useAiKnowledgeUploadStore } from '@/stores';
import { downloadFileFromBlob } from '@/utils/download';
import {
  DeleteOutlined,
  DownloadOutlined,
  PlusOutlined,
  SyncOutlined,
  UploadOutlined,
} from '@antdv-next/icons';
import { useI18n } from '@mud/ui/locales';
import { Button, message, Tooltip } from 'antdv-next';

import KnowledgeChunksDrawer from '../components/knowledge-chunks-drawer.vue';
import KnowledgeOcrProofreadDrawer from '../components/knowledge-ocr-proofread-drawer.vue';
import ManualBoundaryModal from './components/manual-boundary-modal.vue';
import { canDownloadOriginal } from '../utils/helpers';
import DocumentTablePanel from './components/document-table-panel.vue';
import { DOCUMENTS_PANEL_KEY } from './composables/documents-panel-context';
import { useDocumentBatchActions } from './composables/use-document-batch-actions';
import { useDocumentPermissions } from './composables/use-document-permissions';
import { useDocumentQuery } from './composables/use-document-query';
import { useDocumentRowActions } from './composables/use-document-row-actions';
import { useProofreadEntry } from './composables/use-proofread-entry';
import DocumentPickerModal from './document-picker-modal.vue';
import DocumentUploadModal from './document-upload-modal.vue';
import DocumentsSearchForm from './documents-search.vue';
import { createDocumentPresenters } from './utils/document-presenters';

defineOptions({ name: 'AiKnowledgeDocumentsPanel' });

const props = defineProps<{
  knowledge: AiKnowledgeWorkspace;
  knowledgeId: string;
  /** 摘要计数变化时自增，驱动当前页刷新 */
  refreshToken: number;
}>();

const emit = defineEmits<{ changed: [] }>();

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

const knowledgeId = computed(() => props.knowledgeId);
const permissions = useDocumentPermissions(computed(() => props.knowledge));
const presenters = createDocumentPresenters(t);
/** manual 仅在不绑定管线且库级预设为 manual 时生效，避免展示无效入口 */
const manualBoundariesAvailable = computed(
  () =>
    !props.knowledge.activePipelineVersionId &&
    props.knowledge.chunkingPreset === 'manual',
);

/** 搜索表单与表格实例由壳持有，查询组合式函数只消费（避免反向依赖组件类型） */
const searchFormRef = ref<DocumentSearchFormInstance>();
const tableRef = ref<null | VxeGridInstance<AiKnowledgeDocument>>(null);

const query = useDocumentQuery({
  knowledgeId,
  searchFormRef,
  tableRef,
});

function handleChanged() {
  emit('changed');
}

const rowActions = useDocumentRowActions({
  canRead: () => permissions.canRead.value,
  canRemoveDocument: () => permissions.canRemoveDocument.value,
  canReprocess: () => permissions.canReprocess.value,
  knowledgeId,
  manualBoundariesAvailable,
  onChanged: handleChanged,
  openManualBoundaries,
  presenters,
  refresh: query.refresh,
});
const batchActions = useDocumentBatchActions({
  knowledgeId,
  onChanged: handleChanged,
  refresh: query.refresh,
  reload: query.reload,
  selectedRows: query.selectedRows,
});

// —— 上传入口 ——

const uploadStore = useAiKnowledgeUploadStore();
const uploadOpen = ref(false);

/** 当前库排队中 / 上传中的任务数：工具栏按钮据此展示后台进度并保持可点击 */
const uploadActiveCount = computed(
  () =>
    uploadStore
      .tasksOf(props.knowledgeId)
      .filter((task) => task.status === 'queued' || task.status === 'uploading')
      .length,
);

/** 上传按钮仅按库启停禁用（后台有任务时仍可点开弹窗查看进度） */
const uploadDisabled = computed(() => !permissions.knowledgeEnabled.value);
const uploadDisabledReason = computed(() =>
  permissions.knowledgeEnabled.value
    ? ''
    : t('pages.ai.knowledge.knowledgeDisabledTip'),
);

function openUploadModal() {
  if (!permissions.canUpload.value) {
    return;
  }
  uploadOpen.value = true;
}

let unsubscribeSettled: (() => void) | null = null;

/** 批次结束且至少成功一个文件时回第 1 页（新行按 CreateTime DESC 落在首位）并通知父级更新摘要 */
function subscribeSettled() {
  unsubscribeSettled?.();
  unsubscribeSettled = uploadStore.onSettled(props.knowledgeId, () => {
    query.reload();
    handleChanged();
  });
}
subscribeSettled();
watch(() => props.knowledgeId, subscribeSettled);
onBeforeUnmount(() => unsubscribeSettled?.());

// —— 导出与弹窗状态 ——

const exportingDocuments = ref(false);

async function handleExportDocuments() {
  exportingDocuments.value = true;
  try {
    const blob = await aiKnowledgeDocumentExport(
      props.knowledgeId,
      query.currentFilters(),
    );
    downloadFileFromBlob({
      fileName: t('pages.ai.knowledge.exportFileName', {
        name: props.knowledge.name,
      }),
      source: blob,
    });
  } catch (caught) {
    message.error(
      caught instanceof Error
        ? caught.message
        : t('pages.ai.knowledge.exportDocumentsFailed'),
    );
  } finally {
    exportingDocuments.value = false;
  }
}

const chunksOpen = ref(false);
const chunksDocumentId = ref<ID | null>(null);
const chunksFileName = ref('');

// —— OCR 人工校对抽屉 ——

const proofread = useProofreadEntry(handleChanged, query.refresh);

// —— 人工切块边界（manual 预设）——

const manualOpen = ref(false);
const manualDocumentId = ref<ID | null>(null);
const manualFileName = ref('');
const manualBoundariesJson = ref<null | string>(null);

function openManualBoundaries(document: {
  fileName: string;
  id: ID;
  manualBoundariesJson?: null | string;
}) {
  manualDocumentId.value = document.id;
  manualFileName.value = document.fileName;
  manualBoundariesJson.value = document.manualBoundariesJson ?? null;
  manualOpen.value = true;
}
/** 原文视图与下载能力位：与内容端点同口径，避免展示必然 403 的入口 */
const chunksCanViewOriginal = ref(false);
const chunksCanDownloadOriginal = ref(false);

const pickerOpen = ref(false);

function openPicker() {
  if (!permissions.canImportFromCenter.value) {
    return;
  }
  pickerOpen.value = true;
}

/** 导入提交后回第 1 页（新行按 CreateTime DESC 落在首位）并通知父级更新摘要计数 */
function handlePickerChanged() {
  query.reload();
  handleChanged();
}

/**
 * 文档查看抽屉只需要 id + 文件名，不依赖当前页列表（分页后仍可用）。
 * 原文入口按行级能力位（Ready + 源文档下载权）与库启用状态求值，与内容端点一致。
 */
function openChunks(document: {
  canDownloadOriginal?: boolean;
  fileName: string;
  id: ID;
  status: AiKnowledgeDocument['status'];
}) {
  chunksDocumentId.value = document.id;
  chunksFileName.value = document.fileName;
  const originalAccessible =
    permissions.canRead.value &&
    permissions.knowledgeEnabled.value &&
    canDownloadOriginal(document);
  chunksCanViewOriginal.value = originalAccessible;
  chunksCanDownloadOriginal.value = originalAccessible;
  chunksOpen.value = true;
}

// 权限与查询的 ref/计算属性铺平进响应式上下文，表格分区按普通值消费
const permissionState = reactive({ ...permissions });
const queryState = reactive({ ...query });

provide(
  DOCUMENTS_PANEL_KEY,
  reactive({
    ...permissionState,
    ...queryState,
    batch: batchActions,
    chunksDocumentId,
    chunksFileName,
    chunksOpen,
    openChunks,
    openManualBoundaries,
    openPicker,
    openProofread: proofread.openProofread,
    openUploadModal,
    pickerOpen,
    presenters,
    rowActions,
    uploadActiveCount,
    uploadDisabled,
    uploadDisabledReason,
    uploadOpen,
  }) as unknown as DocumentsPanelContext,
);

watch(
  () => props.refreshToken,
  () => query.refresh(),
);
</script>

<template>
  <div class="flex h-full min-h-0 flex-col gap-3">
    <DocumentsSearchForm
      ref="searchFormRef"
      @reset="query.reload"
      @submit="query.handleSearchSubmit"
    >
      <template #toolbar>
        <Tooltip
          v-if="permissions.canUpload.value"
          :title="uploadDisabledReason"
        >
          <span>
            <Button
              :disabled="uploadDisabled"
              :icon="h(UploadOutlined)"
              type="primary"
              @click="openUploadModal"
            >
              {{
                uploadActiveCount > 0
                  ? $t('pages.ai.knowledge.uploadQueueActive', {
                      count: uploadActiveCount,
                    })
                  : $t('pages.ai.knowledge.uploadDocument')
              }}
            </Button>
          </span>
        </Tooltip>
        <Tooltip :title="permissions.importDisabledReason.value">
          <span>
            <Button
              :disabled="!permissions.canImportFromCenter.value"
              :icon="h(PlusOutlined)"
              @click="openPicker"
            >
              {{ $t('pages.ai.knowledge.importFromDocumentCenter') }}
            </Button>
          </span>
        </Tooltip>
        <Button
          v-if="permissions.canExportDocuments.value"
          :icon="h(DownloadOutlined)"
          :loading="exportingDocuments"
          @click="handleExportDocuments"
        >
          {{ $t('pages.ai.knowledge.exportDocuments') }}
        </Button>
        <Button
          :disabled="
            query.selectedRows.value.length === 0 ||
            !permissions.canReprocess.value
          "
          :icon="h(SyncOutlined)"
          @click="batchActions.handleBatchReprocess"
        >
          {{ $t('pages.ai.knowledge.batchReprocess') }}
        </Button>
        <Button
          v-access:code="['ai:knowledge:document:remove']"
          danger
          :disabled="
            query.selectedRows.value.length === 0 ||
            !permissions.canRemoveDocument.value
          "
          :icon="h(DeleteOutlined)"
          @click="batchActions.handleBatchRemove"
        >
          {{ $t('pages.ai.knowledge.batchRemove') }}
        </Button>
      </template>
    </DocumentsSearchForm>

    <DocumentTablePanel />

    <KnowledgeChunksDrawer
      v-model:open="chunksOpen"
      :can-download-original="chunksCanDownloadOriginal"
      :can-view-original="chunksCanViewOriginal"
      :document-id="chunksDocumentId"
      :file-name="chunksFileName"
      :knowledge-id="knowledgeId"
    />

    <KnowledgeOcrProofreadDrawer
      v-if="proofread.documentId"
      v-model:open="proofread.open"
      :document-id="proofread.documentId"
      :file-name="proofread.fileName"
      :initial-page="proofread.initialPage"
      :knowledge-id="knowledgeId"
      @changed="proofread.handleChanged"
    />

    <DocumentPickerModal
      v-model:open="pickerOpen"
      :knowledge-id="knowledgeId"
      @changed="handlePickerChanged"
    />

    <ManualBoundaryModal
      v-if="manualDocumentId"
      v-model:open="manualOpen"
      :document-id="manualDocumentId"
      :file-name="manualFileName"
      :initial-boundaries-json="manualBoundariesJson"
      :knowledge-id="knowledgeId"
      @changed="handleChanged"
    />

    <DocumentUploadModal
      v-model:open="uploadOpen"
      :default-ocr-mode="knowledge.defaultOcrMode"
      :disabled="uploadDisabled"
      :knowledge-id="knowledgeId"
      :knowledge-name="knowledge.name"
    />
  </div>
</template>
