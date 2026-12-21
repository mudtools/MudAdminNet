<script setup lang="ts">
import type { DocumentRecycleItem } from '@/api/document/model';
import type { VxeGridInstance, VxeGridListeners } from 'vxe-table';

import {
  computed,
  h,
  onBeforeUnmount,
  onMounted,
  ref,
  useTemplateRef,
} from 'vue';
import { useRouter } from 'vue-router';

import {
  documentRecycleClear,
  documentRecycleDownload,
  documentRecycleList,
  documentRecyclePolicy,
  documentRecyclePurge,
  documentRecycleRestore,
} from '@/api/document';
import { Page, useVbenModal } from '@/components';
import { useAccess } from '@/components/access';
import {
  resolveQueryFormValues,
  useTableQuery,
  withDefaultVxeGridOptions,
} from '@/components/vxe-table';
import { downloadFileFromBlob } from '@/utils/download';
import {
  documentDownloadName,
  errorMessage,
  formatFileSize,
} from '@/views/document/shared';
import { useDocumentCategories } from '@/views/document/use-document-categories';
import { DeleteOutlined, UndoOutlined } from '@antdv-next/icons';
import { formatDateTime } from '@mud/foundation';
import { useI18n } from '@mud/ui/locales';
import {
  Alert,
  Button,
  message,
  Modal,
  Popconfirm,
  Space,
  Spin,
} from 'antdv-next';
import { VxeGrid } from 'vxe-table';

import documentPreviewModal from '../list/document-preview-modal.vue';
import { columns } from './data';
import RecycleSearch from './recycle-search.vue';

defineOptions({ name: 'DocumentRecycle' });

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

const router = useRouter();

const { hasAccessByCodes } = useAccess();
const canRestore = hasAccessByCodes(['document:recycle:restore']);
const canPurge = hasAccessByCodes(['document:recycle:purge']);
const canPreview = hasAccessByCodes(['document:document:preview']);
const canDownload = hasAccessByCodes(['document:document:download']);

const searchFormRef = ref<InstanceType<typeof RecycleSearch>>();
const { categories, load: loadCategoryTree } = useDocumentCategories();
const tableLoading = ref(false);
const selectedKeys = ref<string[]>([]);
const retentionDays = ref(0);
const clearing = ref(false);

const hasSelection = computed(() => selectedKeys.value.length > 0);

const gridOptions = withDefaultVxeGridOptions<DocumentRecycleItem>({
  checkboxConfig: {
    highlight: true,
    reserve: true,
  },
  columns,
  height: 'auto',
  keepSource: true,
  pagerConfig: {},
  proxyConfig: {
    showLoading: false,
    ajax: {
      query: async ({ page }, formValues) => {
        const values = await resolveQueryFormValues(searchFormRef, formValues);
        const keyword = String(values.keyword ?? '').trim();
        tableLoading.value = true;
        try {
          return await documentRecycleList({
            categoryId:
              values.categoryId && values.categoryId !== 'ALL'
                ? values.categoryId
                : undefined,
            keyword: keyword || undefined,
            pageNum: page.currentPage,
            pageSize: page.pageSize,
          });
        } catch (caught) {
          message.error(
            errorMessage(caught, t('pages.document.recycle.loadFailed')),
          );
          return { rows: [], total: 0 };
        } finally {
          tableLoading.value = false;
        }
      },
    },
  },
  rowConfig: {
    keyField: 'id',
  },
  toolbarConfig: {
    slots: {
      buttons: 'toolbar-left',
    },
  },
  id: 'document-recycle-index',
});

const gridEvents: VxeGridListeners = {
  checkboxAll: syncSelectionFromGrid,
  checkboxChange: syncSelectionFromGrid,
};

const tableRef =
  useTemplateRef<VxeGridInstance<DocumentRecycleItem>>('tableRef');
const { query, reload } = useTableQuery(
  searchFormRef,
  tableRef,
  syncSelectionFromGrid,
);

// 回收站预览与列表共用同一预览壳，仅通过 recycled / 标题键区分
const [DocumentPreviewModal, documentPreviewModalApi] = useVbenModal({
  connectedComponent: documentPreviewModal,
});

function getGridSelectedRows() {
  const table = tableRef.value;
  if (!table) {
    return [];
  }
  return [
    ...table.getCheckboxRecords(),
    ...table.getCheckboxReserveRecords(),
  ] as DocumentRecycleItem[];
}

function syncSelectionFromGrid() {
  selectedKeys.value = getGridSelectedRows().map((row) => String(row.id));
}

function clearSelection() {
  selectedKeys.value = [];
  tableRef.value?.clearCheckboxRow();
  tableRef.value?.clearCheckboxReserve();
}

async function loadCategories() {
  try {
    await loadCategoryTree();
  } catch (caught) {
    message.error(
      errorMessage(caught, t('pages.document.recycle.categoryLoadFailed')),
    );
  }
}

function handleSearchSubmit(data: Record<string, any>) {
  clearSelection();
  reload(data);
}

function handleSearchReset() {
  clearSelection();
  reload();
}

function openPreview(record: DocumentRecycleItem) {
  documentPreviewModalApi.setData({
    canDownload,
    document: record,
    recycled: true,
    titleKey: 'pages.document.recycle.previewTitle',
  });
  documentPreviewModalApi.open();
}

async function handleDownload(record: DocumentRecycleItem) {
  try {
    const blob = await documentRecycleDownload(record.id);
    downloadFileFromBlob({
      fileName: documentDownloadName(record.name, record.fileSuffix),
      source: blob,
    });
  } catch (caught) {
    message.error(
      errorMessage(caught, t('pages.document.recycle.downloadFailed')),
    );
  }
}

async function handleRestore(record: DocumentRecycleItem) {
  try {
    await documentRecycleRestore([record.id]);
    message.success(t('pages.document.recycle.restoreSuccess'));
    tableRef.value?.setCheckboxRow(record, false);
    await query();
  } catch (caught) {
    message.error(
      errorMessage(caught, t('pages.document.recycle.restoreFailed')),
    );
  }
}

async function handlePurge(record: DocumentRecycleItem) {
  try {
    await documentRecyclePurge([record.id]);
    message.success(t('pages.document.recycle.purgeSuccess'));
    tableRef.value?.setCheckboxRow(record, false);
    await query();
  } catch (caught) {
    showPurgeError(caught, t('pages.document.recycle.purgeFailed'));
  }
}

/** 知识库引用阻断时提供深链，避免用户在文档模块反复尝试。 */
function showPurgeError(caught: unknown, fallback: string) {
  const text = errorMessage(caught, fallback);
  // i18n-ignore：后端错误文案为中文，用于判断是否知识库占用
  if (!text.includes('知识库')) {
    message.error(text);
    return;
  }
  Modal.error({
    content: text,
    okText: t('pages.document.recycle.goKnowledgeBase'),
    onOk: () => {
      void router.push({ path: '/ai-knowledge/library' });
    },
    title: t('pages.document.recycle.referencedByKnowledge'),
  });
}

async function handleBatchRestore() {
  if (selectedKeys.value.length === 0) {
    return;
  }
  try {
    await documentRecycleRestore(selectedKeys.value);
    message.success(
      t('pages.document.recycle.batchRestoreSuccess', {
        count: selectedKeys.value.length,
      }),
    );
    clearSelection();
    await query();
  } catch (caught) {
    message.error(
      errorMessage(caught, t('pages.document.recycle.batchRestoreFailed')),
    );
  }
}

async function handleBatchPurge() {
  if (selectedKeys.value.length === 0) {
    return;
  }
  try {
    await documentRecyclePurge(selectedKeys.value);
    message.success(
      t('pages.document.recycle.purgeCount', {
        count: selectedKeys.value.length,
      }),
    );
    clearSelection();
    await query();
  } catch (caught) {
    showPurgeError(caught, t('pages.document.recycle.batchPurgeFailed'));
  }
}

async function handleClear() {
  clearing.value = true;
  try {
    const count = await documentRecycleClear();
    message.success(
      count > 0
        ? t('pages.document.recycle.purgeCount', { count })
        : t('pages.document.recycle.cleared'),
    );
    clearSelection();
    await query();
  } catch (caught) {
    showPurgeError(caught, t('pages.document.recycle.clearFailed'));
  } finally {
    clearing.value = false;
  }
}

/** 当前时间基准：60s 刷新一次，保证跨天/停留时剩余天数与分享页口径一致。 */
const now = ref(Date.now());
let timer: number | undefined;

/** 剩余保留天数：0 表示已到期，等待后台清理。 */
function remainingDays(deletedTime: string): null | number {
  if (retentionDays.value <= 0 || !deletedTime) {
    return null;
  }
  const expireAt =
    new Date(deletedTime).getTime() + retentionDays.value * 24 * 60 * 60 * 1000;
  return Math.max(0, Math.ceil((expireAt - now.value) / (24 * 60 * 60 * 1000)));
}

async function loadPolicy() {
  try {
    const policy = await documentRecyclePolicy();
    retentionDays.value = policy.recycleRetentionDays || 0;
  } catch {
    // 策略获取失败不影响列表；仅隐藏保留天数提示。
  }
}

function formatTime(value?: null | string) {
  return formatDateTime(value ?? undefined) || '-';
}

onMounted(() => {
  void loadCategories();
  void loadPolicy();
  timer = window.setInterval(() => {
    now.value = Date.now();
  }, 60_000);
});

onBeforeUnmount(() => {
  window.clearInterval(timer);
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
        <RecycleSearch
          ref="searchFormRef"
          :categories="categories"
          @reset="handleSearchReset"
          @submit="handleSearchSubmit"
        >
          <template #toolbar>
            <Space>
              <Button
                :disabled="!hasSelection || !canRestore"
                :icon="h(UndoOutlined)"
                @click="handleBatchRestore"
              >
                {{ $t('pages.document.recycle.batchRestore') }}
              </Button>
              <Popconfirm
                :title="$t('pages.document.recycle.batchPurgeConfirm')"
                @confirm="handleBatchPurge"
              >
                <Button
                  danger
                  :disabled="!hasSelection || !canPurge"
                  :icon="h(DeleteOutlined)"
                >
                  {{ $t('pages.document.recycle.batchPurge') }}
                </Button>
              </Popconfirm>
              <Popconfirm
                :title="$t('pages.document.recycle.clearConfirm')"
                @confirm="handleClear"
              >
                <Button
                  v-if="canPurge"
                  danger
                  :icon="h(DeleteOutlined)"
                  :loading="clearing"
                >
                  {{ $t('pages.document.recycle.clearTitle') }}
                </Button>
              </Popconfirm>
            </Space>
          </template>
        </RecycleSearch>
        <Alert
          v-if="retentionDays > 0"
          class="shrink-0"
          :message="
            $t('pages.document.recycle.retentionHint', {
              days: retentionDays,
            })
          "
          show-icon
          type="info"
        />
        <div class="bg-card min-h-0 flex-1 overflow-hidden rounded-lg">
          <VxeGrid
            ref="tableRef"
            class="pt-0 pb-2"
            v-bind="gridOptions"
            v-on="gridEvents"
          >
            <template #toolbar-left>
              <div class="text-[16px] font-medium">
                {{ $t('pages.document.recycle.listTitle') }}
              </div>
            </template>
            <template #name="{ row }">
              <div class="font-medium">{{ row.name }}</div>
              <div class="text-muted-foreground text-xs">{{ row.code }}</div>
            </template>
            <template #fileSize="{ row }">
              {{ formatFileSize(row.fileSize) }}
            </template>
            <template #ownerName="{ row }">
              {{ row.ownerName || row.ownerId }}
            </template>
            <template #deletedByName="{ row }">
              {{ row.deletedByName || '-' }}
            </template>
            <template #deletedTime="{ row }">
              {{ formatTime(row.deletedTime) }}
              <span
                v-if="remainingDays(row.deletedTime) !== null"
                class="text-muted-foreground ml-1"
              >
                {{
                  $t('pages.document.recycle.remainingDays', {
                    days: remainingDays(row.deletedTime),
                  })
                }}
              </span>
            </template>
            <template #action="{ row }">
              <Space size="small">
                <Button
                  v-if="canPreview"
                  size="small"
                  type="link"
                  @click="openPreview(row)"
                >
                  {{ $t('pages.common.preview') }}
                </Button>
                <Button
                  v-if="canDownload"
                  size="small"
                  type="link"
                  @click="handleDownload(row)"
                >
                  {{ $t('pages.common.download') }}
                </Button>
                <Button
                  v-if="canRestore"
                  size="small"
                  type="link"
                  @click="handleRestore(row)"
                >
                  {{ $t('pages.document.recycle.restore') }}
                </Button>
                <Popconfirm
                  v-if="canPurge"
                  :title="$t('pages.document.recycle.purgeConfirm')"
                  @confirm="handlePurge(row)"
                >
                  <Button danger size="small" type="link">
                    {{ $t('pages.document.recycle.purge') }}
                  </Button>
                </Popconfirm>
              </Space>
            </template>
            <template #loading>
              <Spin :spinning="true" size="large" />
            </template>
          </VxeGrid>
        </div>
      </div>
    </Spin>
    <DocumentPreviewModal />
  </Page>
</template>
