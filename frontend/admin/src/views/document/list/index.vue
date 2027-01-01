<script setup lang="ts">
import type { DocumentItem, DocumentTag } from '@/api/document/model';
import type { VxeGridInstance } from 'vxe-table';

import { computed, onMounted, ref, useTemplateRef } from 'vue';

import { documentTagList } from '@/api/document';
import { Page } from '@/components';
import { useAccess } from '@/components/access';
import { renderDict } from '@/utils/render';
import {
  knowledgeStatusColor,
  knowledgeStatusLabel,
} from '@/views/document/knowledge-status';
import { formatDocumentTime, formatFileSize } from '@/views/document/shared';
import { useDocumentCategories } from '@/views/document/use-document-categories';
import { DictEnum } from '@mud/foundation';
import { CardActions } from '@mud/ui/business/entity-card';
import { ViewModeSwitch } from '@mud/ui/business/view-mode-switch';
import { useMudI18n } from '@mud/ui/locales';
import { Alert, Empty, Spin, Tag } from 'antdv-next';
import { VxeGrid } from 'vxe-table';

import DocumentCardGrid from './components/DocumentCardGrid.vue';
import DocumentListToolbar from './components/DocumentListToolbar.vue';
import {
  createCardPermissions,
  createDocumentCardActions,
  createDocumentPermissions,
  loadDocumentLookups,
} from './document-list-model';
import DocumentSearch from './document-search.vue';
import { useDocumentActions } from './use-document-actions';
import { useDocumentBatchActions } from './use-document-batch-actions';
import { useDocumentListView } from './use-document-list-view';
import { useDocumentSelection } from './use-document-selection';

defineOptions({ name: 'DocumentList' });

const { t } = useMudI18n();

const { hasAccessByCodes } = useAccess();
const permissions = createDocumentPermissions(hasAccessByCodes);

const searchFormRef = ref<InstanceType<typeof DocumentSearch>>();
const { categories, load: loadCategoryTree } = useDocumentCategories();
const tags = ref<DocumentTag[]>([]);
const lookupWarning = ref('');
const tagOptions = computed(() =>
  tags.value.map((tag) => ({ label: tag.name, value: String(tag.id) })),
);

const tableRef = useTemplateRef<VxeGridInstance<DocumentItem>>('tableRef');

/**
 * 卡片与表格共用同一份筛选条件：表格走 vxe 代理查询，卡片走分页请求。
 * 无列表权限时不发起请求，直接空页（与表格侧的门禁提示保持一致）。
 */
let syncSelectionCheckbox: () => void = () => {};
const listView = useDocumentListView({
  canList: permissions.canList,
  searchFormRef,
  syncCheckbox: () => syncSelectionCheckbox(),
  tableRef,
});
const { tableLoading } = listView;

const selection = useDocumentSelection({
  getCardRows: () => listView.cardRows.value,
  getTable: () => tableRef.value,
  t,
});
syncSelectionCheckbox = selection.syncCheckboxFromSelection;

const {
  viewMode,
  page,
  cardRows,
  cardTotal,
  refreshing,
  refresh,
  handleSearchSubmit,
  handleSearchReset,
  setViewMode,
  filtersActive,
  gridOptions,
  handleClearFilters,
  onGridPageChange,
  onPanelPageChange,
  onPanelPageSizeChange,
  panelStatus,
} = listView;

const actions = useDocumentActions({
  canDownload: permissions.canDownload,
  canEdit: permissions.canEdit,
  canPreview: permissions.canPreview,
  canSetPermission: permissions.canSetPermission,
  categories,
  refresh: () => listView.refresh(),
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
  handleExport,
  handleRowAction,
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
    refresh: () => listView.refresh(),
    selectedKeys: selection.selectedKeys,
    t,
  });

const cardPermissions = createCardPermissions(permissions);
const {
  canAddCategory,
  canDownload,
  canEdit,
  canList,
  canRemove,
  canShare,
  canUpload,
} = permissions;
const { selectedKeys, setCardSelected } = selection;

function getRowActions(record: DocumentItem) {
  return createDocumentCardActions(record, permissions, t, handleRowAction);
}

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

async function onSearchSubmit(values: Record<string, any>) {
  selection.clearSelection();
  await handleSearchSubmit(values);
}

async function onSearchReset() {
  selection.clearSelection();
  await handleSearchReset();
}

onMounted(() => {
  void loadLookups();
  void selection.loadPolicy();
});
</script>

<template>
  <Page :auto-content-height="true">
    <Spin
      :delay="300"
      :spinning="tableLoading"
      :styles="{ root: { height: '100%' }, container: { height: '100%' } }"
      size="large"
    >
      <div class="flex h-full flex-col gap-3">
        <DocumentSearch
          ref="searchFormRef"
          :categories="categories"
          :tag-options="tagOptions"
          @reset="onSearchReset"
          @submit="onSearchSubmit"
        >
          <template #toolbar>
            <div class="flex min-w-0 flex-wrap items-center gap-2">
              <ViewModeSwitch
                :model-value="viewMode"
                @update:model-value="setViewMode"
              />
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
            @page-change="onGridPageChange"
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
              <CardActions :items="getRowActions(row)" />
            </template>
            <template #loading>
              <Spin :spinning="true" size="large" />
            </template>
          </VxeGrid>

          <DocumentCardGrid
            v-else
            :card-permissions="cardPermissions"
            :filtered="filtersActive"
            :page-num="page.pageNum"
            :page-size="page.pageSize"
            :refreshing="refreshing"
            :rows="cardRows"
            :selected-keys="selectedKeys"
            :status="panelStatus"
            :total="cardTotal"
            @action="handleRowAction"
            @clear-filters="handleClearFilters"
            @retry="() => refresh()"
            @toggle-select="setCardSelected"
            @update:page-num="onPanelPageChange"
            @update:page-size="onPanelPageSizeChange"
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
