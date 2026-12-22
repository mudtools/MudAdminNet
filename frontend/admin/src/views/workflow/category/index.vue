<script setup lang="ts">
import type { TreeImportAdapter } from '@/api/tree-import';
import type { Recordable } from '@/types';
import type { VxeGridInstance } from 'vxe-table';

import { h, nextTick, ref, useTemplateRef } from 'vue';

import {
  categoryExport,
  categoryImportExcel,
  categoryImportParse,
  categoryImportParseText,
  categoryImportTemplate,
  categoryImportText,
  categoryImportTreeTemplate,
  categoryList,
  categoryRemove,
} from '@/api/workflow/category';
import { ExportButton, Page, useVbenModal } from '@/components';
import { useAccess } from '@/components/access';
import { SearchForm } from '@/components/table';
import { TreeImportModal } from '@/components/tree-import';
import {
  resolveQueryFormValues,
  useTableQuery,
  withDefaultVxeGridOptions,
} from '@/components/vxe-table';
import { $t } from '@/locales';
import {
  ImportOutlined,
  MenuFoldOutlined,
  MenuUnfoldOutlined,
  PlusOutlined,
} from '@antdv-next/icons';
import { Popconfirm, Space, Spin } from 'antdv-next';
import { VxeGrid } from 'vxe-table';

import StartScopeModalComponent from '../components/start-scope-modal.vue';
import categoryModal from './category-modal.vue';
import { columns } from './data';

const searchFormRef = ref<InstanceType<typeof SearchForm>>();

/** 行内动作按权限码显隐（与后端 [RequirePermission] 一一对应） */
const { hasAccessByCodes } = useAccess();

const tableLoading = ref(false);

const gridOptions = withDefaultVxeGridOptions<Recordable<any>>({
  columns,
  height: 'auto',
  keepSource: true,
  pagerConfig: {
    enabled: false,
  },
  proxyConfig: {
    showLoading: false,
    ajax: {
      query: async (_, formValues) => {
        const values = await resolveQueryFormValues(searchFormRef, formValues);
        tableLoading.value = true;
        try {
          const resp = await categoryList({
            ...values,
          });
          return { rows: resp };
        } finally {
          tableLoading.value = false;
        }
      },
      // 默认请求接口后展开全部 不需要可以删除这段
      querySuccess: () => {
        nextTick(() => {
          expandAll();
        });
      },
    },
  },
  /**
   * 虚拟滚动  默认关闭
   */
  scrollY: {
    enabled: false,
    gt: 0,
  },
  rowConfig: {
    keyField: 'categoryId',
  },
  treeConfig: {
    parentField: 'parentId',
    rowField: 'categoryId',
    transform: true,
  },
  // 表格全局唯一表示 保存列配置需要用到
  id: 'workflow-category-index',
  toolbarConfig: {
    slots: {
      buttons: 'toolbar-left',
      tools: 'toolbar-right',
    },
  },
});

const tableRef = useTemplateRef<VxeGridInstance<Recordable<any>>>('tableRef');
const { query, reload } = useTableQuery(searchFormRef, tableRef);

const [CategoryModal, modalApi] = useVbenModal({
  connectedComponent: categoryModal,
});

const [StartScopeModal, startScopeModalApi] = useVbenModal({
  connectedComponent: StartScopeModalComponent,
});

const [CategoryImportModal, categoryImportModalApi] = useVbenModal({
  connectedComponent: TreeImportModal,
});

/** 批量导入通道：仅在打开入口时创建 */
function createCategoryImportAdapter(): TreeImportAdapter {
  return {
    downloadTemplate: () => categoryImportTemplate(),
    downloadTreeTemplate: () => categoryImportTreeTemplate(),
    importExcel: (selected) => categoryImportExcel(selected),
    importText: (value) => categoryImportText(value),
    parseExcel: (selected) => categoryImportParse(selected),
    parseText: (value) => categoryImportParseText(value),
  };
}

function handleImport() {
  categoryImportModalApi.setData({
    api: createCategoryImportAdapter(),
    name: $t('pages.workflow.category.list'),
    title: $t('pages.common.treeImport.title'),
  });
  categoryImportModalApi.open();
}

function handleStartScope(row: Recordable<any>) {
  startScopeModalApi.setData({
    id: String(row.categoryId),
    name: row.categoryName,
    target: 'category',
  });
  startScopeModalApi.open();
}

function handleAdd(row?: Recordable<any>) {
  modalApi.setData({ parentId: row?.categoryId });
  modalApi.open();
}

async function handleEdit(row: Recordable<any>) {
  modalApi.setData({ id: row.categoryId });
  modalApi.open();
}

async function handleDelete(row: Recordable<any>) {
  await categoryRemove(row.categoryId);
  // 取消该行选中状态，避免 reserve 记录残留
  tableRef.value?.setCheckboxRow(row, false);
  await query();
}

function expandAll() {
  tableRef.value?.setAllTreeExpand(true);
}

function collapseAll() {
  tableRef.value?.setAllTreeExpand(false);
}

function handleSearchSubmit(data: Record<string, any>) {
  reload(data);
}

async function buildExportParams() {
  return (await searchFormRef.value?.getValues()) ?? {};
}

function handleSearchReset() {
  reload();
}
</script>

<template>
  <Page :auto-content-height="true">
    <Spin
      :styles="{ root: { height: '100%' }, container: { height: '100%' } }"
      :spinning="tableLoading"
      size="large"
      :delay="300"
    >
      <div class="flex h-full flex-col gap-3">
        <SearchForm
          ref="searchFormRef"
          :fields="[]"
          @submit="handleSearchSubmit"
          @reset="handleSearchReset"
        >
          <template #toolbar>
            <Space>
              <a-button
                v-access:code="['workflow:category:add']"
                :icon="h(PlusOutlined)"
                type="primary"
                @click="handleAdd"
              >
                {{ $t('pages.common.add') }}
              </a-button>
              <a-button
                v-access:code="['workflow:category:add']"
                :icon="h(ImportOutlined)"
                @click="handleImport"
              >
                {{ $t('pages.common.import') }}
              </a-button>
              <ExportButton
                :api="categoryExport"
                :file-name="$t('pages.workflow.category.title')"
                :permission="['workflow:category:export']"
                :params="buildExportParams"
              />
            </Space>
          </template>
        </SearchForm>
        <div class="bg-card flex-1 overflow-hidden rounded-lg">
          <VxeGrid ref="tableRef" class="pt-0 pb-2" v-bind="gridOptions">
            <template #toolbar-left>
              <div class="text-[16px] font-medium">
                {{ $t('pages.workflow.category.list') }}
              </div>
            </template>
            <template #toolbar-right>
              <Space>
                <a-button :icon="h(MenuFoldOutlined)" @click="collapseAll">
                  {{ $t('pages.common.collapse') }}
                </a-button>
                <a-button :icon="h(MenuUnfoldOutlined)" @click="expandAll">
                  {{ $t('pages.common.expand') }}
                </a-button>
              </Space>
            </template>
            <template #action="{ row }">
              <Space>
                <action-button
                  v-if="hasAccessByCodes(['workflow:definition:scope'])"
                  @click.stop="handleStartScope(row)"
                >
                  {{ $t('pages.workflow.category.startScope') }}
                </action-button>
                <action-button
                  v-access:code="['workflow:category:edit']"
                  @click.stop="handleEdit(row)"
                >
                  {{ $t('pages.common.edit') }}
                </action-button>
                <action-button
                  variant="link"
                  color="green"
                  v-access:code="['workflow:category:edit']"
                  @click.stop="handleAdd(row)"
                >
                  {{ $t('pages.common.add') }}
                </action-button>
                <!--
                  Popconfirm 整体按权限码显隐（而非在子元素上挂 v-access）：
                  v-access 在 mounted 时 el.remove()，会留下一个没有 trigger 的空 Popconfirm。
                -->
                <Popconfirm
                  v-if="hasAccessByCodes(['workflow:category:remove'])"
                  placement="left"
                  :title="$t('pages.common.deleteConfirm')"
                  @confirm="handleDelete(row)"
                >
                  <action-button danger @click.stop="">
                    {{ $t('pages.common.delete') }}
                  </action-button>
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
    <CategoryModal @reload="() => query()" />
    <StartScopeModal @reload="() => query()" />
    <CategoryImportModal @reload="() => query()" />
  </Page>
</template>
