<script setup lang="ts">
import type { DocumentCategory } from '@/api/document/model';
import type { TreeImportAdapter } from '@/api/tree-import';
import type { VxeGridInstance } from 'vxe-table';

import { h, nextTick, ref, useTemplateRef } from 'vue';

import {
  documentCategoryImportExcel,
  documentCategoryImportParse,
  documentCategoryImportParseText,
  documentCategoryImportTemplate,
  documentCategoryImportText,
  documentCategoryImportTreeTemplate,
  documentCategoryRemove,
  documentCategoryTree,
} from '@/api/document';
import { Page, useVbenModal } from '@/components';
import { useAccess } from '@/components/access';
import { TreeImportModal } from '@/components/tree-import';
import {
  useTableQuery,
  withDefaultVxeGridOptions,
} from '@/components/vxe-table';
import { buildCategoryTree, errorMessage } from '@/views/document/shared';
import { useDocumentCategories } from '@/views/document/use-document-categories';
import {
  ImportOutlined,
  NodeCollapseOutlined,
  NodeExpandOutlined,
  PlusOutlined,
} from '@antdv-next/icons';
import { formatDateTime } from '@mud/foundation';
import { IconifyIcon } from '@mud/ui/icons';
import { useI18n } from '@mud/ui/locales';
import { Button, message, Popconfirm, Space, Spin, Tag } from 'antdv-next';
import { VxeGrid } from 'vxe-table';

import categoryModal from './category-modal.vue';
import { columns } from './data';

defineOptions({ name: 'DocumentCategory' });

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

const { hasAccessByCodes } = useAccess();
const canAdd = hasAccessByCodes(['document:category:add']);
const canEdit = hasAccessByCodes(['document:category:edit']);
const canRemove = hasAccessByCodes(['document:category:remove']);

const rows = ref<DocumentCategory[]>([]);
const tableLoading = ref(false);
const { setCategories } = useDocumentCategories();

const gridOptions = withDefaultVxeGridOptions<DocumentCategory>({
  columns,
  height: 'auto',
  keepSource: true,
  pagerConfig: {
    enabled: false,
  },
  proxyConfig: {
    showLoading: false,
    ajax: {
      query: async () => {
        tableLoading.value = true;
        try {
          rows.value = buildCategoryTree((await documentCategoryTree()) ?? []);
          // 本页拿到的是最新树，直接回填共享缓存，其它页面无需再请求。
          setCategories(rows.value);
          return { rows: rows.value };
        } finally {
          tableLoading.value = false;
        }
      },
      querySuccess: () => {
        nextTick(() => tableRef.value?.setAllTreeExpand(true));
      },
    },
  },
  rowConfig: {
    keyField: 'id',
  },
  scrollY: {
    enabled: false,
    gt: 0,
  },
  // 数据已由 buildCategoryTree 组装成带 children 的嵌套树；
  // transform 仅用于「扁平列表 -> 树」，两者同时开启会让子分类丢失。
  treeConfig: {
    children: 'children',
    rowField: 'id',
    transform: false,
  },
  toolbarConfig: {
    slots: {
      buttons: 'toolbar-left',
      tools: 'toolbar-right',
    },
  },
  id: 'document-category-index',
});

const tableRef = useTemplateRef<VxeGridInstance<DocumentCategory>>('tableRef');
const { query } = useTableQuery(ref(), tableRef);

const [CategoryModal, categoryModalApi] = useVbenModal({
  connectedComponent: categoryModal,
});

const [CategoryImportModal, categoryImportModalApi] = useVbenModal({
  connectedComponent: TreeImportModal,
});

/** 批量导入通道：仅在打开入口时创建 */
function createCategoryImportAdapter(): TreeImportAdapter {
  return {
    downloadTemplate: () => documentCategoryImportTemplate(),
    downloadTreeTemplate: () => documentCategoryImportTreeTemplate(),
    importExcel: (selected) => documentCategoryImportExcel(selected),
    importText: (value) => documentCategoryImportText(value),
    parseExcel: (selected) => documentCategoryImportParse(selected),
    parseText: (value) => documentCategoryImportParseText(value),
  };
}

function handleAdd(parent?: DocumentCategory) {
  categoryModalApi.setData({
    categories: rows.value,
    parentId: parent ? String(parent.id) : '0',
    record: null,
  });
  categoryModalApi.open();
}

function handleEdit(record: DocumentCategory) {
  if (record.isSystem) {
    return;
  }
  categoryModalApi.setData({ categories: rows.value, record });
  categoryModalApi.open();
}

async function handleRemove(record: DocumentCategory) {
  try {
    await documentCategoryRemove(record.id);
    message.success(t('pages.document.category.deleted'));
    await query();
  } catch (caught) {
    message.error(
      errorMessage(caught, t('pages.document.category.deleteFailed')),
    );
  }
}

function handleImport() {
  categoryImportModalApi.setData({
    api: createCategoryImportAdapter(),
    name: t('pages.document.category.title'),
    title: t('pages.common.treeImport.title'),
  });
  categoryImportModalApi.open();
}

function expandAll() {
  tableRef.value?.setAllTreeExpand(true);
}

function collapseAll() {
  tableRef.value?.setAllTreeExpand(false);
}

function formatTime(value?: null | string) {
  return formatDateTime(value ?? undefined) || '-';
}
</script>

<template>
  <Page :auto-content-height="true">
    <Spin
      :styles="{ root: { height: '100%' }, container: { height: '100%' } }"
      :delay="300"
      size="large"
      :spinning="tableLoading"
    >
      <div class="bg-card flex h-full flex-col overflow-hidden rounded-lg">
        <VxeGrid ref="tableRef" class="pt-0 pb-2" v-bind="gridOptions">
          <template #toolbar-left>
            <div class="text-[16px] font-medium">
              {{ $t('pages.document.category.title') }}
            </div>
            <div class="ml-2 text-[13px] text-[#999]">
              {{ $t('pages.document.category.hint') }}
            </div>
          </template>
          <template #toolbar-right>
            <Space>
              <Button :icon="h(NodeCollapseOutlined)" @click="collapseAll">
                {{ $t('pages.document.category.collapseAll') }}
              </Button>
              <Button :icon="h(NodeExpandOutlined)" @click="expandAll">
                {{ $t('pages.document.category.expandAll') }}
              </Button>
              <Button
                v-if="canAdd"
                :icon="h(ImportOutlined)"
                @click="handleImport"
              >
                {{ $t('pages.common.import') }}
              </Button>
              <Button
                v-if="canAdd"
                :icon="h(PlusOutlined)"
                type="primary"
                @click="handleAdd()"
              >
                {{ $t('pages.document.category.addCategory') }}
              </Button>
            </Space>
          </template>
          <template #name="{ row }">
            <div class="flex items-center gap-2">
              <span class="font-medium">{{ row.name }}</span>
              <Tag v-if="row.isSystem" color="blue">
                {{ $t('pages.document.category.builtin') }}
              </Tag>
            </div>
          </template>
          <template #icon="{ row }">
            <span v-if="row.icon" class="inline-flex items-center gap-2">
              <IconifyIcon :icon="row.icon" class="size-4" />
              <span class="text-muted-foreground text-xs">{{ row.icon }}</span>
            </span>
            <span v-else class="text-muted-foreground">-</span>
          </template>
          <template #color="{ row }">
            <span class="inline-flex items-center gap-2">
              <span
                class="inline-block size-4 rounded border"
                :style="{ backgroundColor: row.color || 'transparent' }"
              />
              {{ row.color || '-' }}
            </span>
          </template>
          <template #description="{ row }">
            <span class="text-muted-foreground text-xs">
              {{ row.description || '-' }}
            </span>
          </template>
          <template #updateTime="{ row }">
            {{ formatTime(row.updateTime) }}
          </template>
          <template #action="{ row }">
            <Space size="small">
              <Button
                v-if="canAdd"
                size="small"
                type="link"
                @click="handleAdd(row)"
              >
                {{ $t('pages.document.category.addChild') }}
              </Button>
              <Button
                v-if="canEdit && !row.isSystem"
                size="small"
                type="link"
                @click="handleEdit(row)"
              >
                {{ $t('pages.common.edit') }}
              </Button>
              <Popconfirm
                v-if="canRemove && !row.isSystem"
                :title="$t('pages.document.category.deleteConfirm')"
                @confirm="handleRemove(row)"
              >
                <Button danger size="small" type="link">
                  {{ $t('pages.common.delete') }}
                </Button>
              </Popconfirm>
              <span v-if="row.isSystem" class="text-muted-foreground text-xs">
                {{ $t('pages.document.category.readonly') }}
              </span>
            </Space>
          </template>
          <template #loading>
            <Spin :spinning="true" size="large" />
          </template>
        </VxeGrid>
      </div>
    </Spin>
    <CategoryModal @reload="query" />
    <CategoryImportModal @reload="query" />
  </Page>
</template>
