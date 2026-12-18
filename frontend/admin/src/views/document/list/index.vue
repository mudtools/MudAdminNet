<script setup lang="ts">
import type {
  AllowedDocumentAction,
  DocumentItem,
  DocumentTag,
} from '@/api/document/model';
import type { VxeGridInstance } from 'vxe-table';

import type { DocumentTranslator } from './document-list-model';

import { computed, h, nextTick, onMounted, ref, useTemplateRef } from 'vue';

import { documentList, documentTagList } from '@/api/document';
import { Page } from '@/components';
import { useAccess } from '@/components/access';
import { useTableQuery } from '@/components/vxe-table';
import { dictLabel, findDictOption, getDictOptions } from '@/utils/dict';
import { renderDict } from '@/utils/render';
import { errorMessage, formatFileSize } from '@/views/document/shared';
import { useDocumentCategories } from '@/views/document/use-document-categories';
import { MoreOutlined } from '@antdv-next/icons';
import { DictEnum } from '@mud/foundation';
import { ViewModeSwitch } from '@mud/ui/business/view-mode-switch';
import { useDualViewList } from '@mud/ui/grid/use-dual-view-list';
import { useI18n } from '@mud/ui/locales';
import {
  Alert,
  Button,
  Dropdown,
  Empty,
  message,
  Space,
  Spin,
  Tag,
} from 'antdv-next';
import { VxeGrid } from 'vxe-table';

import DocumentCardGrid from './components/DocumentCardGrid.vue';
import DocumentListToolbar from './components/DocumentListToolbar.vue';
import { createDocumentListGridOptions } from './document-list-grid';
import {
  buildDocumentQuery,
  getRowActionItems as buildRowActionItems,
  createCardPermissions,
  createDocumentPermissions,
  formatDocumentTime,
  isAllowed as isActionAllowed,
  loadDocumentLookups,
} from './document-list-model';
import DocumentSearch from './document-search.vue';
import { useDocumentActions } from './use-document-actions';
import { useDocumentBatchActions } from './use-document-batch-actions';
import { useDocumentSelection } from './use-document-selection';

defineOptions({ name: 'DocumentList' });

const { t } = useI18n() as unknown as { t: DocumentTranslator };

const { hasAccessByCodes } = useAccess();
const permissions = createDocumentPermissions(hasAccessByCodes);

const searchFormRef = ref<InstanceType<typeof DocumentSearch>>();
const { categories, load: loadCategoryTree } = useDocumentCategories();
const tags = ref<DocumentTag[]>([]);
const lookupWarning = ref('');
const tableLoading = ref(false);
const tagOptions = computed(() =>
  tags.value.map((tag) => ({ label: tag.name, value: String(tag.id) })),
);

const tableRef = useTemplateRef<VxeGridInstance<DocumentItem>>('tableRef');

/**
 * 卡片与表格共用同一份筛选条件：表格走 vxe 代理查询，卡片走分页请求。
 * 无列表权限时不发起请求，直接空页（与表格侧的门禁提示保持一致）。
 */
const dual = useDualViewList<DocumentItem>({
  buildQuery: buildDocumentQuery,
  fetch: async (params) => {
    if (!permissions.canList) {
      return { rows: [], total: 0 };
    }
    return documentList(params);
  },
  onError: (caught) => {
    message.error(errorMessage(caught, t('pages.document.list.loadFailed')));
  },
  // 换筛选条件后已勾选行的语境失效
  onSearch: () => selection.clearSelection(),
  onViewChange: async (mode) => {
    if (mode === 'table') {
      await nextTick();
      selection.syncCheckboxFromSelection();
    }
  },
  table: {
    refresh: () => query(),
    search: (values) => reload(values),
  },
});

const selection = useDocumentSelection({
  getCardRows: () => dual.cardRows.value,
  getTable: () => tableRef.value,
  t,
});

const gridOptions = createDocumentListGridOptions({
  searchFormRef,
  syncChecked: () => void nextTick(selection.syncCheckboxFromSelection),
  tableLoading,
});

const { query, reload } = useTableQuery(
  searchFormRef,
  tableRef,
  () => void nextTick(selection.syncCheckboxFromSelection),
);

const {
  viewMode,
  cardRows,
  cardLoading,
  cardPage,
  totalPages,
  refresh,
  handleSearchSubmit,
  handleSearchReset,
  previousPage,
  nextPage,
} = dual;

const actions = useDocumentActions({
  canDownload: permissions.canDownload,
  canEdit: permissions.canEdit,
  canPreview: permissions.canPreview,
  canSetPermission: permissions.canSetPermission,
  categories,
  refresh: () => dual.refresh(),
  searchFormRef,
  t,
  tagOptions,
  uncheckRow: (record) => {
    selection.setSelected(record, false);
    tableRef.value?.setCheckboxRow(record, false);
  },
});

const {
  DocumentEditModal,
  DocumentKnowledgeModal,
  DocumentMoveModal,
  DocumentPreviewModal,
  DocumentShareModal,
  PermissionModal,
  exporting,
  openCardKnowledgeImport,
  openCardShare,
  openEdit,
  openPermission,
  openPreview,
  handleDownload,
  handleExport,
  handleRemove,
  handleRowAction,
  handleStatusAction,
} = actions;

const { batchDownloading, batchMenuItems, handleBatchAction } =
  useDocumentBatchActions({
    canDownload: permissions.canDownload,
    canEdit: permissions.canEdit,
    canRemove: permissions.canRemove,
    canShare: permissions.canShare,
    clearSelection: selection.clearSelection,
    ensureBatchWithinLimit: selection.ensureBatchWithinLimit,
    getSelectedRows: selection.getSelectedRows,
    hasSelection: selection.hasSelection,
    openMove: actions.openMove,
    openShare: actions.openShare,
    refresh: () => dual.refresh(),
    selectedKeys: selection.selectedKeys,
    t,
  });

const cardPermissions = createCardPermissions(permissions);
const {
  canAddCategory,
  canDownload,
  canEdit,
  canList,
  canPreview,
  canRemove,
  canShare,
  canUpload,
} = permissions;
const { selectedKeys, setCardSelected } = selection;

function isAllowed(record: DocumentItem, action: AllowedDocumentAction) {
  return isActionAllowed(record, action);
}

function getRowActionItems(record: DocumentItem) {
  return buildRowActionItems(record, permissions, t);
}

// 知识库导入状态统一取 ai_knowledge_doc_status 字典，未命中回退原始状态值
const knowledgeStatusColor = (status?: string) =>
  findDictOption(getDictOptions(DictEnum.AI_KNOWLEDGE_DOC_STATUS), status)
    ?.listClass;
const knowledgeStatusLabel = (status: string) =>
  dictLabel(getDictOptions(DictEnum.AI_KNOWLEDGE_DOC_STATUS), status);

/** 上传弹窗默认值来自搜索表单；分类回退到第一个可选分类 */
function getUploadDefaults() {
  const values = searchFormRef.value?.getValues?.() ?? {};
  return {
    categoryId:
      typeof values.categoryId === 'string' ? values.categoryId : undefined,
    tagIds: Array.isArray(values.tagIds) ? values.tagIds : [],
  };
}

async function loadLookups() {
  lookupWarning.value = await loadDocumentLookups(
    loadCategoryTree,
    (params) => documentTagList(params),
    tags,
    t,
  );
}

onMounted(() => {
  void loadLookups();
  void selection.loadPolicy();
});
</script>

<template>
  <Page :auto-content-height="true">
    <Spin
      :styles="{ root: { height: '100%' }, container: { height: '100%' } }"
      :delay="300"
      size="large"
      :spinning="tableLoading"
    >
      <div class="flex h-full flex-col gap-3">
        <DocumentSearch
          ref="searchFormRef"
          :categories="categories"
          :tag-options="tagOptions"
          @reset="handleSearchReset"
          @submit="handleSearchSubmit"
        >
          <template #toolbar>
            <div class="flex min-w-0 flex-wrap items-center gap-2">
              <ViewModeSwitch v-model="viewMode" />
              <span class="bg-border mx-1 h-5 w-px shrink-0" />
              <DocumentListToolbar
                :batch-downloading="batchDownloading"
                :batch-menu-items="batchMenuItems"
                :can-add-category="canAddCategory"
                :can-download="canDownload"
                :can-edit="canEdit"
                :can-list="canList"
                :can-remove="canRemove"
                :can-share="canShare"
                :can-upload="canUpload"
                :categories="categories"
                :exporting="exporting"
                :get-upload-defaults="getUploadDefaults"
                :refresh="refresh"
                :selected-count="selectedKeys.length"
                :tag-options="tagOptions"
                @batch-action="handleBatchAction"
                @create-category="$router.push('/document/category')"
                @export="handleExport"
              />
            </div>
          </template>
        </DocumentSearch>

        <Alert
          v-if="lookupWarning"
          class="shrink-0"
          :message="lookupWarning"
          type="warning"
          show-icon
        />

        <div class="bg-card min-h-0 flex-1 overflow-hidden rounded-lg">
          <div v-if="!canList" class="p-3">
            <Empty :description="$t('pages.document.list.noPermission')" />
          </div>
          <VxeGrid
            v-else-if="viewMode === 'table'"
            ref="tableRef"
            class="pt-0 pb-2"
            v-bind="gridOptions"
            v-on="selection.gridEvents"
          >
            <template #toolbar-left>
              <div class="text-[16px] font-medium">
                {{ $t('pages.document.list.title') }}
              </div>
            </template>
            <template #name="{ row }">
              <div class="font-medium">{{ row.name }}</div>
              <div class="text-muted-foreground text-xs">{{ row.code }}</div>
            </template>
            <template #tags="{ row }">
              <Tag
                v-for="tag in row.tags || []"
                :key="tag.id"
                :color="tag.color"
              >
                {{ tag.name }}
              </Tag>
              <span
                v-if="!row.tags?.length"
                class="text-muted-foreground text-xs"
              >
                -
              </span>
            </template>
            <template #knowledge="{ row }">
              <Tag
                v-for="item in row.knowledgeImports || []"
                :key="item.knowledgeId"
                :color="knowledgeStatusColor(item.status)"
                :title="`${item.knowledgeName}：${knowledgeStatusLabel(item.status)}${item.lastError ? `（${item.lastError}）` : ''}`"
              >
                {{ item.knowledgeName }} ·
                {{ knowledgeStatusLabel(item.status) }}
              </Tag>
              <span
                v-if="!row.knowledgeImports?.length"
                class="text-muted-foreground text-xs"
              >
                -
              </span>
            </template>
            <template #status="{ row }">
              <component
                :is="
                  renderDict(row.status ?? '', DictEnum.DOCUMENT_STATUS, {
                    fallback: row.status ?? '',
                  })
                "
              />
            </template>
            <template #fileSize="{ row }">
              {{ formatFileSize(row.fileSize) }}
            </template>
            <template #ownerName="{ row }">
              {{ row.ownerName || row.ownerId }}
            </template>
            <template #updateTime="{ row }">
              {{ formatDocumentTime(row.updateTime) }}
            </template>
            <template #action="{ row }">
              <Space size="small">
                <Button
                  v-if="canPreview && isAllowed(row, 'view')"
                  size="small"
                  type="link"
                  @click="openPreview(row)"
                >
                  {{ $t('pages.common.preview') }}
                </Button>
                <Button
                  v-if="canDownload && isAllowed(row, 'download')"
                  size="small"
                  type="link"
                  @click="handleDownload(row)"
                >
                  {{ $t('pages.common.download') }}
                </Button>
                <Button
                  v-if="canEdit && isAllowed(row, 'edit')"
                  size="small"
                  type="link"
                  @click="openEdit(row)"
                >
                  {{ $t('pages.common.edit') }}
                </Button>
                <Dropdown
                  v-if="getRowActionItems(row).length"
                  :menu="{
                    items: getRowActionItems(row),
                    onClick: (info: { key: number | string }) =>
                      handleRowAction(String(info.key), row),
                  }"
                  :trigger="['click']"
                >
                  <Button :icon="h(MoreOutlined)" size="small" type="link">
                    {{ $t('pages.common.more') }}
                  </Button>
                </Dropdown>
              </Space>
            </template>
            <template #loading>
              <Spin :spinning="true" size="large" />
            </template>
          </VxeGrid>

          <DocumentCardGrid
            v-else
            :card-permissions="cardPermissions"
            :loading="cardLoading"
            :page-num="cardPage.pageNum"
            :rows="cardRows"
            :selected-keys="selectedKeys"
            :total-pages="totalPages"
            @download="handleDownload"
            @edit="openEdit"
            @knowledge="openCardKnowledgeImport"
            @next="nextPage"
            @permission="openPermission"
            @prev="previousPage"
            @preview="openPreview"
            @remove="handleRemove"
            @share="openCardShare"
            @status="handleStatusAction"
            @toggle-select="setCardSelected"
          />
        </div>
      </div>
    </Spin>

    <DocumentEditModal @reload="refresh" />
    <DocumentMoveModal @reload="refresh" />
    <DocumentShareModal />
    <DocumentPreviewModal />
    <DocumentKnowledgeModal @reload="refresh" />
    <PermissionModal @reload="refresh" />
  </Page>
</template>
