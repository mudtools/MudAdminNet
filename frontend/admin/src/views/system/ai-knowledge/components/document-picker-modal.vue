<script setup lang="ts">
import type { DocumentCategory, DocumentItem } from '@/api/document/model';

import { computed, ref, watch } from 'vue';

import {
  documentBatchKnowledgeImport,
  documentCategoryTree,
  documentList,
} from '@/api/document';
import { useI18n } from '@mud/ui/locales';
import {
  Alert,
  Button,
  Empty,
  Input,
  message,
  Modal,
  Select,
  Spin,
  Table,
  Tag,
  Tooltip,
  TreeSelect,
} from 'antdv-next';

import { formatSize, pickImportableDocuments } from '../helpers';

type StatusFilter = 'All' | DocumentItem['status'];

const props = defineProps<{
  knowledgeId: string;
  open: boolean;
}>();

const emit = defineEmits<{
  changed: [];
  'update:open': [value: boolean];
}>();

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

const PAGE_SIZE = 20;
/** 与后端 `DocumentKnowledgeImportLimits.MaxDocuments` 保持一致 */
const MAX_DOCUMENTS = 100;
/** 关键词长度护栏（后端二期补齐，前端先限制） */
const KEYWORD_MAX = 64;

const loading = ref(false);
const submitting = ref(false);
const error = ref('');
const rows = ref<DocumentItem[]>([]);
const total = ref(0);
const pageNum = ref(1);
const keyword = ref('');
const categoryId = ref<string | undefined>();
const status = ref<StatusFilter>('Published');
const categories = ref<DocumentCategory[]>([]);
const selectedRowKeys = ref<string[]>([]);
/** 跨页选择只保留 id 与行数据，提交与未发布校验都需要完整行 */
const selectedMap = new Map<string, DocumentItem>();

const columns = computed(() => [
  { dataIndex: 'name', key: 'name', title: t('pages.document.list.name') },
  {
    dataIndex: 'categoryName',
    key: 'categoryName',
    title: t('pages.system.aiKnowledge.documentPickerCategory'),
    width: 130,
  },
  {
    key: 'status',
    title: t('pages.system.aiKnowledge.documentPickerStatus'),
    width: 90,
  },
  {
    key: 'fileSize',
    title: t('pages.system.aiKnowledge.columnSize'),
    width: 100,
  },
  {
    dataIndex: 'ownerName',
    key: 'ownerName',
    title: t('pages.document.list.owner'),
    width: 120,
  },
  {
    key: 'importState',
    title: t('pages.system.aiKnowledge.documentPickerImportState'),
    width: 130,
  },
]);

const statusOptions = computed(() => [
  {
    label: t('pages.system.aiKnowledge.documentPickerStatusAll'),
    value: 'All',
  },
  {
    label: t('pages.system.aiKnowledge.publishedLabel'),
    value: 'Published',
  },
  { label: t('pages.system.aiKnowledge.draftLabel'), value: 'Draft' },
  { label: t('pages.system.aiKnowledge.archivedLabel'), value: 'Archived' },
]);

interface CategoryOption {
  children?: CategoryOption[];
  title: string;
  value: string;
}

/** 分类树 → TreeSelect 选项（只保留 id 与名称，分类重名时仍按 id 精确过滤） */
const categoryTree = computed<CategoryOption[]>(() => {
  const walk = (nodes: DocumentCategory[]): CategoryOption[] =>
    nodes.map((node) => ({
      children: node.children?.length ? walk(node.children) : undefined,
      title: node.name,
      value: String(node.id),
    }));
  return walk(categories.value);
});

const pageGroups = computed(() =>
  pickImportableDocuments(rows.value, props.knowledgeId),
);
const selectableIds = computed(
  () => new Set(pageGroups.value.selectable.map((row) => String(row.id))),
);
const importedIds = computed(
  () => new Set(pageGroups.value.imported.map((row) => String(row.id))),
);
const noEditIds = computed(
  () => new Set(pageGroups.value.noEdit.map((row) => String(row.id))),
);

const limitReached = computed(
  () => selectedRowKeys.value.length >= MAX_DOCUMENTS,
);

const rowSelection = computed(() => ({
  getCheckboxProps: (record: DocumentItem) => {
    const key = String(record.id);
    if (!selectableIds.value.has(key)) {
      return { disabled: true };
    }
    return { disabled: limitReached.value && !selectedMap.has(key) };
  },
  onChange: (keys: (number | string)[], selectedRows: DocumentItem[]) => {
    selectedRowKeys.value = keys.map(String);
    for (const row of selectedRows) {
      selectedMap.set(String(row.id), row);
    }
    // 取消勾选的行不会出现在 selectedRows 里，按当前页可选集合差集清理
    for (const key of [...selectedMap.keys()]) {
      if (!selectedRowKeys.value.includes(key)) {
        selectedMap.delete(key);
      }
    }
  },
  preserveSelectedRowKeys: true,
  selectedRowKeys: selectedRowKeys.value,
}));

async function load() {
  loading.value = true;
  try {
    const result = await documentList({
      categoryId: categoryId.value,
      keyword: keyword.value.trim() || undefined,
      pageNum: pageNum.value,
      pageSize: PAGE_SIZE,
      status: status.value === 'All' ? undefined : status.value,
    });
    rows.value = result.rows ?? [];
    total.value = result.total ?? 0;
    error.value = '';
  } catch (caught) {
    rows.value = [];
    total.value = 0;
    error.value =
      caught instanceof Error
        ? caught.message
        : t('pages.system.aiKnowledge.documentPickerLoadFailed');
  } finally {
    loading.value = false;
  }
}

async function loadCategories() {
  try {
    categories.value = (await documentCategoryTree()) ?? [];
  } catch {
    // 分类只是筛选辅助，失败时退化为不过滤，不阻塞选文档
    categories.value = [];
  }
}

function resetSelection() {
  selectedRowKeys.value = [];
  selectedMap.clear();
}

function search() {
  pageNum.value = 1;
  void load();
}

function resetFilters() {
  keyword.value = '';
  categoryId.value = undefined;
  status.value = 'Published';
  pageNum.value = 1;
  void load();
}

/** 未发布内容导入前二次确认（D-8）：读者会按本库授权看到其内容 */
function confirmUnpublished(): Promise<boolean> {
  return new Promise((resolve) => {
    Modal.confirm({
      cancelText: t('pages.common.cancel'),
      content: t('pages.system.aiKnowledge.documentPickerDraftWarning'),
      okText: t('pages.common.confirm'),
      onCancel: () => resolve(false),
      onOk: () => resolve(true),
      title: t('pages.common.tip'),
    });
  });
}

function close() {
  emit('update:open', false);
}

async function handleSubmit() {
  const selected = [...selectedMap.values()];
  if (selected.length === 0) {
    message.error(t('pages.system.aiKnowledge.documentPickerSelectRequired'));
    return;
  }
  if (
    selected.some((row) => row.status !== 'Published') &&
    !(await confirmUnpublished())
  ) {
    return;
  }
  submitting.value = true;
  try {
    const result = await documentBatchKnowledgeImport({
      documentIds: selected.map((row) => String(row.id)),
      knowledgeIds: [props.knowledgeId],
    });
    const submitted = result.submittedDocumentIds.length;
    const duplicated = result.duplicatedDocumentIds.length;
    if (submitted > 0) {
      message.success(
        t('pages.system.aiKnowledge.importSubmitted', { count: submitted }),
      );
    }
    if (duplicated > 0) {
      message.info(
        t('pages.system.aiKnowledge.importDuplicated', { count: duplicated }),
      );
    }
    if (submitted === 0 && duplicated === 0) {
      message.info(t('pages.system.aiKnowledge.importNothing'));
    }
    emit('changed');
    close();
  } catch (caught) {
    // 服务端中文错误直接透传（停用库、无权限、超上限均由后端裁决）
    message.error(
      caught instanceof Error
        ? caught.message
        : t('pages.system.aiKnowledge.importFailed'),
    );
  } finally {
    submitting.value = false;
  }
}

watch(
  () => props.open,
  (open) => {
    resetSelection();
    error.value = '';
    pageNum.value = 1;
    keyword.value = '';
    categoryId.value = undefined;
    status.value = 'Published';
    if (!open) {
      rows.value = [];
      total.value = 0;
      return;
    }
    void loadCategories();
    void load();
  },
  { immediate: true },
);
</script>

<template>
  <Modal
    :cancel-text="$t('pages.common.cancel')"
    :confirm-loading="submitting"
    :ok-button-props="{ disabled: selectedRowKeys.length === 0 }"
    :ok-text="$t('pages.system.aiKnowledge.importFromDocumentCenter')"
    :open="open"
    :title="$t('pages.system.aiKnowledge.documentPickerTitle')"
    :width="960"
    @cancel="close"
    @ok="handleSubmit"
  >
    <div class="mb-3 flex flex-wrap items-center gap-2">
      <Input
        v-model:value="keyword"
        allow-clear
        class="w-56"
        :maxlength="KEYWORD_MAX"
        :placeholder="$t('pages.system.aiKnowledge.documentPickerKeyword')"
        @press-enter="search"
      />
      <TreeSelect
        v-model:value="categoryId"
        allow-clear
        class="w-48"
        :placeholder="$t('pages.system.aiKnowledge.documentPickerCategory')"
        :tree-data="categoryTree"
      />
      <Select v-model:value="status" class="w-36" :options="statusOptions" />
      <Button type="primary" @click="search">
        {{ $t('pages.common.query') }}
      </Button>
      <Button @click="resetFilters">{{ $t('pages.common.reset') }}</Button>
    </div>

    <Alert v-if="error" class="mb-3" :message="error" show-icon type="error" />

    <div class="text-muted-foreground mb-2 flex flex-wrap gap-x-4 text-xs">
      <span>
        {{
          $t('pages.system.aiKnowledge.documentPickerSelected', {
            count: selectedRowKeys.length,
          })
        }}
      </span>
      <span>
        {{
          $t('pages.system.aiKnowledge.documentPickerLimit', {
            max: MAX_DOCUMENTS,
          })
        }}
      </span>
    </div>

    <Spin :spinning="loading">
      <Table
        v-if="rows.length > 0 || loading"
        :columns="columns"
        :data-source="rows"
        :pagination="{
          current: pageNum,
          pageSize: PAGE_SIZE,
          showSizeChanger: false,
          showQuickJumper: true,
          showTotal: (value: number) =>
            t('pages.system.aiKnowledge.documentTotal', { count: value }),
          total,
        }"
        :row-selection="rowSelection"
        row-key="id"
        size="small"
        @change="
          (pagination) => {
            pageNum = pagination.current ?? 1;
            load();
          }
        "
      >
        <template #bodyCell="{ column, record }">
          <template v-if="column.key === 'name'">
            <div class="font-medium">{{ record.name }}</div>
            <div class="text-muted-foreground text-xs">{{ record.code }}</div>
          </template>
          <template v-else-if="column.key === 'status'">
            <Tag>
              {{
                record.status === 'Published'
                  ? $t('pages.system.aiKnowledge.publishedLabel')
                  : record.status === 'Draft'
                    ? $t('pages.system.aiKnowledge.draftLabel')
                    : $t('pages.system.aiKnowledge.archivedLabel')
              }}
            </Tag>
          </template>
          <template v-else-if="column.key === 'fileSize'">
            {{ formatSize(Number(record.fileSize)) }}
          </template>
          <template v-else-if="column.key === 'importState'">
            <Tooltip
              v-if="importedIds.has(String(record.id))"
              :title="$t('pages.system.aiKnowledge.documentPickerAlreadyIn')"
            >
              <Tag color="default">
                {{ $t('pages.system.aiKnowledge.documentPickerAlreadyIn') }}
              </Tag>
            </Tooltip>
            <Tooltip
              v-else-if="noEditIds.has(String(record.id))"
              :title="$t('pages.system.aiKnowledge.documentPickerNoEdit')"
            >
              <Tag color="orange">
                {{ $t('pages.system.aiKnowledge.documentPickerNoEdit') }}
              </Tag>
            </Tooltip>
            <span v-else class="text-muted-foreground text-xs">—</span>
          </template>
        </template>
      </Table>
      <Empty
        v-else
        :description="$t('pages.system.aiKnowledge.documentPickerEmpty')"
      />
    </Spin>

    <div class="text-muted-foreground mt-3 text-xs">
      {{ $t('pages.system.aiKnowledge.documentPickerHint') }}
    </div>
  </Modal>
</template>
