<script setup lang="ts">
import type { DocumentCategory, DocumentItem } from '@/api/document/model';

import { computed, ref, watch } from 'vue';

import { documentCategoryTree, documentList } from '@/api/document';
import { formatFileSize } from '@mud/foundation/document';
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

import { pickImportableDocuments } from './helpers';

type StatusFilter = 'All' | DocumentItem['status'];

const props = withDefaults(
  defineProps<{
    /** 提交前钩子；返回 false 中止提交（如未发布内容二次确认） */
    beforeSubmit?: (rows: DocumentItem[]) => boolean | Promise<boolean>;
    /** 打开时的默认状态筛选；`All` 表示不限状态（审计等历史查询场景） */
    defaultStatus?: StatusFilter;
    /** 仅 `showImportState` 为 true 时生效：按目标知识库标记「已在库 / 无编辑权限」 */
    knowledgeId?: string;
    /** 最多可选数量；0 表示不限制 */
    maxSelect?: number;
    mode?: 'multiple' | 'single';
    okText?: string;
    open: boolean;
    /** 是否展示知识库导入状态列，并限制已导入/无编辑权限的文档不可选 */
    showImportState?: boolean;
    /** 自定义提交动作；返回 false 时保持弹窗打开（如批量导入失败） */
    submitHandler?: (
      rows: DocumentItem[],
    ) => boolean | Promise<boolean | void> | void;
    title?: string;
  }>(),
  {
    defaultStatus: 'All',
    maxSelect: 0,
    mode: 'multiple',
    okText: '',
    showImportState: false,
    title: '',
  },
);

const emit = defineEmits<{
  finish: [rows: DocumentItem[]];
  'update:open': [value: boolean];
}>();

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

const PAGE_SIZE = 20;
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
const status = ref<StatusFilter>(props.defaultStatus);
const categories = ref<DocumentCategory[]>([]);
const selectedRowKeys = ref<string[]>([]);
/** 跨页选择只保留 id 与行数据，提交与未发布校验都需要完整行 */
const selectedMap = new Map<string, DocumentItem>();

const columns = computed(() => {
  const list = [
    {
      dataIndex: 'name',
      key: 'name',
      title: t('pages.components.documentSelect.columnName'),
    },
    {
      dataIndex: 'categoryName',
      key: 'categoryName',
      title: t('pages.components.documentSelect.category'),
      width: 130,
    },
    {
      key: 'status',
      title: t('pages.components.documentSelect.columnStatus'),
      width: 90,
    },
    {
      key: 'fileSize',
      title: t('pages.components.documentSelect.columnSize'),
      width: 100,
    },
    {
      dataIndex: 'ownerName',
      key: 'ownerName',
      title: t('pages.components.documentSelect.columnOwner'),
      width: 120,
    },
  ];
  if (props.showImportState) {
    list.push({
      dataIndex: 'importState',
      key: 'importState',
      title: t('pages.components.documentSelect.columnImportState'),
      width: 130,
    });
  }
  return list;
});

const statusOptions = computed(() => [
  {
    label: t('pages.components.documentSelect.statusAll'),
    value: 'All',
  },
  {
    label: t('pages.components.documentSelect.statusPublished'),
    value: 'Published',
  },
  { label: t('pages.components.documentSelect.statusDraft'), value: 'Draft' },
  {
    label: t('pages.components.documentSelect.statusArchived'),
    value: 'Archived',
  },
]);

function statusLabel(value: string) {
  switch (value) {
    case 'Archived': {
      return t('pages.components.documentSelect.statusArchived');
    }
    case 'Draft': {
      return t('pages.components.documentSelect.statusDraft');
    }
    case 'Published': {
      return t('pages.components.documentSelect.statusPublished');
    }
    default: {
      return value || '-';
    }
  }
}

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
  props.showImportState && props.knowledgeId
    ? pickImportableDocuments(rows.value, props.knowledgeId)
    : {
        imported: [] as DocumentItem[],
        noEdit: [] as DocumentItem[],
        selectable: rows.value,
      },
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
  () => props.maxSelect > 0 && selectedRowKeys.value.length >= props.maxSelect,
);

const rowSelection = computed(() => ({
  getCheckboxProps: (record: DocumentItem) => {
    const key = String(record.id);
    if (props.mode === 'single') {
      return { disabled: !selectableIds.value.has(key) };
    }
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
    // 取消勾选的行不会出现在 selectedRows 里，按已选 key 差集清理
    for (const key of [...selectedMap.keys()]) {
      if (!selectedRowKeys.value.includes(key)) {
        selectedMap.delete(key);
      }
    }
  },
  preserveSelectedRowKeys: true,
  selectedRowKeys: selectedRowKeys.value,
  type: props.mode === 'single' ? ('radio' as const) : ('checkbox' as const),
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
        : t('pages.components.documentSelect.loadFailed');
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
  status.value = props.defaultStatus;
  pageNum.value = 1;
  void load();
}

function close() {
  emit('update:open', false);
}

async function handleSubmit() {
  if (props.mode === 'single' && selectedRowKeys.value.length === 0) {
    message.error(t('pages.components.documentSelect.selectRequired'));
    return;
  }
  const selected = selectedRowKeys.value
    .map((key) => selectedMap.get(key))
    .filter((row): row is DocumentItem => Boolean(row));
  if (selected.length === 0) {
    message.error(t('pages.components.documentSelect.selectRequired'));
    return;
  }

  if (props.beforeSubmit && !(await props.beforeSubmit(selected))) {
    return;
  }

  submitting.value = true;
  try {
    if (props.submitHandler) {
      const result = await props.submitHandler(selected);
      if (result === false) {
        return;
      }
    }
    emit('finish', selected);
    close();
  } catch (caught) {
    // 服务端中文错误直接透传（停用库、无权限、超上限等均由后端裁决）
    message.error(
      caught instanceof Error
        ? caught.message
        : t('pages.components.documentSelect.submitFailed'),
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
    status.value = props.defaultStatus;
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
    :ok-text="okText || $t('pages.common.confirm')"
    :open="open"
    :title="title || $t('pages.components.documentSelect.defaultTitle')"
    :width="960"
    @cancel="close"
    @ok="handleSubmit"
  >
    <div class="mb-3 flex flex-wrap items-center gap-2">
      <Input
        v-model:value="keyword"
        allow-clear
        class="min-w-0 flex-1"
        :maxlength="KEYWORD_MAX"
        :placeholder="$t('pages.components.documentSelect.keywordPlaceholder')"
        @press-enter="search"
      />
      <TreeSelect
        v-model:value="categoryId"
        allow-clear
        class="w-48"
        :placeholder="$t('pages.components.documentSelect.category')"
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
          $t('pages.components.documentSelect.selectedCount', {
            count: selectedRowKeys.length,
          })
        }}
      </span>
      <span v-if="maxSelect > 0">
        {{
          $t('pages.components.documentSelect.limit', {
            max: maxSelect,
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
            t('pages.components.documentSelect.total', { count: value }),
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
            <Tag>{{ statusLabel(record.status) }}</Tag>
          </template>
          <template v-else-if="column.key === 'fileSize'">
            {{ formatFileSize(record.fileSize) }}
          </template>
          <template v-else-if="column.key === 'importState'">
            <Tooltip
              v-if="importedIds.has(String(record.id))"
              :title="$t('pages.components.documentSelect.alreadyIn')"
            >
              <Tag color="default">
                {{ $t('pages.components.documentSelect.alreadyIn') }}
              </Tag>
            </Tooltip>
            <Tooltip
              v-else-if="noEditIds.has(String(record.id))"
              :title="$t('pages.components.documentSelect.noEdit')"
            >
              <Tag color="orange">
                {{ $t('pages.components.documentSelect.noEdit') }}
              </Tag>
            </Tooltip>
            <span v-else class="text-muted-foreground text-xs">—</span>
          </template>
        </template>
      </Table>
      <Empty
        v-else
        :description="$t('pages.components.documentSelect.empty')"
      />
    </Spin>

    <div class="text-muted-foreground mt-3 text-xs">
      {{ $t('pages.components.documentSelect.hint') }}
    </div>
  </Modal>
</template>
