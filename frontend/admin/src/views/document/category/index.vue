<script setup lang="ts">
import type { DocumentCategory } from '@/api/document/model';
import type { VxeGridInstance } from 'vxe-table';

import { h, nextTick, ref, useTemplateRef } from 'vue';

import { documentCategoryRemove, documentCategoryTree } from '@/api/document';
import { Page, useVbenModal } from '@/components';
import { useAccess } from '@/components/access';
import {
  useTableQuery,
  withDefaultVxeGridOptions,
} from '@/components/vxe-table';
import { buildCategoryTree, errorMessage } from '@/views/document/shared';
import { useDocumentCategories } from '@/views/document/use-document-categories';
import {
  NodeCollapseOutlined,
  NodeExpandOutlined,
  PlusOutlined,
} from '@antdv-next/icons';
import { formatDateTime } from '@mud/foundation';
import { IconifyIcon } from '@mud/ui/icons';
import { Button, message, Popconfirm, Space, Spin, Tag } from 'antdv-next';
import { VxeGrid } from 'vxe-table';

import categoryModal from './category-modal.vue';
import { columns } from './data';

defineOptions({ name: 'DocumentCategory' });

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
    message.success('分类已删除');
    await query();
  } catch (caught) {
    message.error(errorMessage(caught, '分类删除失败'));
  }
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
            <div class="text-[16px] font-medium">文档分类</div>
            <div class="ml-2 text-[13px] text-[#999]">
              内置分类只读；自定义分类最多 8 层，有子分类或文档时不可删除
            </div>
          </template>
          <template #toolbar-right>
            <Space>
              <Button :icon="h(NodeCollapseOutlined)" @click="collapseAll">
                全部折叠
              </Button>
              <Button :icon="h(NodeExpandOutlined)" @click="expandAll">
                全部展开
              </Button>
              <Button
                v-if="canAdd"
                :icon="h(PlusOutlined)"
                type="primary"
                @click="handleAdd()"
              >
                新增分类
              </Button>
            </Space>
          </template>
          <template #name="{ row }">
            <div class="flex items-center gap-2">
              <span class="font-medium">{{ row.name }}</span>
              <Tag v-if="row.isSystem" color="blue">内置</Tag>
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
                新增子分类
              </Button>
              <Button
                v-if="canEdit && !row.isSystem"
                size="small"
                type="link"
                @click="handleEdit(row)"
              >
                编辑
              </Button>
              <Popconfirm
                v-if="canRemove && !row.isSystem"
                title="确认删除该分类？有子分类或文档时后端将拒绝删除。"
                @confirm="handleRemove(row)"
              >
                <Button danger size="small" type="link">删除</Button>
              </Popconfirm>
              <span v-if="row.isSystem" class="text-muted-foreground text-xs">
                只读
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
  </Page>
</template>
