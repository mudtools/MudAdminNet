<script setup lang="ts">
import type { Dept } from '@/api/system/dept/model';
import type { TreeImportAdapter } from '@/api/tree-import';
import type { VxeGridInstance, VxeGridListeners } from 'vxe-table';

import { h, nextTick, ref, useTemplateRef } from 'vue';

import {
  deptImportExcel,
  deptImportParse,
  deptImportParseText,
  deptImportTemplate,
  deptImportText,
  deptImportTreeTemplate,
  deptList,
  deptRemove,
} from '@/api/system/dept';
import { Page, useVbenModal } from '@/components';
import { TreeImportModal } from '@/components/tree-import';
import {
  resolveQueryFormValues,
  useTableQuery,
  withDefaultVxeGridOptions,
} from '@/components/vxe-table';
import { $t } from '@/locales';
import { eachTree } from '@/utils';
import {
  ImportOutlined,
  MenuFoldOutlined,
  MenuUnfoldOutlined,
  PlusOutlined,
} from '@antdv-next/icons';
import { Popconfirm, Space, Spin } from 'antdv-next';
import { VxeGrid } from 'vxe-table';

import { columns } from './data';
import deptModal from './dept-modal.vue';
import DeptSearchForm from './dept-search.vue';

const searchFormRef = ref<InstanceType<typeof DeptSearchForm>>();

const tableLoading = ref(false);

const expandedAll = ref(false);

const gridOptions = withDefaultVxeGridOptions<Dept>({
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
          const resp = await deptList({
            ...values,
          });
          return { rows: resp };
        } finally {
          tableLoading.value = false;
        }
      },
      // 默认请求接口后展开全部 不需要可以删除这段
      querySuccess: () => {
        // 默认展开 需要加上标记
        eachTree(
          tableRef.value?.getData() ?? [],
          (item) => (item.expand = true),
        );
        nextTick(() => {
          setExpandOrCollapse(true);
        });
      },
    },
  },
  toolbarConfig: {
    slots: {
      buttons: 'toolbar-left',
      tools: 'toolbar-right',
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
    keyField: 'deptId',
  },
  treeConfig: {
    parentField: 'parentId',
    rowField: 'deptId',
    transform: true,
  },
  id: 'system-dept-index',
});

const gridEvents: VxeGridListeners = {
  cellDblclick: (e) => {
    const { row = {} } = e;
    if (!row?.children) {
      return;
    }
    const isExpanded = row?.expand;
    tableRef.value?.setTreeExpand(row, !isExpanded);
    row.expand = !isExpanded;
  },
  // 需要监听使用箭头展开的情况 否则展开/折叠的数据不一致
  toggleTreeExpand: (e) => {
    const { row = {}, expanded } = e;
    row.expand = expanded;
  },
};

const tableRef = useTemplateRef<VxeGridInstance<Dept>>('tableRef');
const { query, reload } = useTableQuery(searchFormRef, tableRef);

const [DeptModal, modalApi] = useVbenModal({
  connectedComponent: deptModal,
});

const [DeptImportModal, deptImportModalApi] = useVbenModal({
  connectedComponent: TreeImportModal,
});

/** 批量导入通道：仅在打开入口时创建，避免页面初始化即触达全部导入接口 */
function createDeptImportAdapter(): TreeImportAdapter {
  return {
    downloadTemplate: () => deptImportTemplate(),
    downloadTreeTemplate: () => deptImportTreeTemplate(),
    importExcel: (selected) => deptImportExcel(selected),
    importText: (value) => deptImportText(value),
    parseExcel: (selected) => deptImportParse(selected),
    parseText: (value) => deptImportParseText(value),
  };
}

function handleAdd() {
  modalApi.setData({ update: false });
  modalApi.open();
}

function handleImport() {
  deptImportModalApi.setData({
    api: createDeptImportAdapter(),
    name: $t('pages.system.dept.list'),
    title: $t('pages.common.treeImport.title'),
  });
  deptImportModalApi.open();
}

function handleSubAdd(row: Dept) {
  const { deptId } = row;
  modalApi.setData({ id: deptId, update: false });
  modalApi.open();
}

async function handleEdit(record: Dept) {
  modalApi.setData({ id: record.deptId, update: true });
  modalApi.open();
}

async function handleDelete(row: Dept) {
  await deptRemove(row.deptId);
  await query();
}

/**
 * 全部展开/折叠
 * @param expand 是否展开
 */
function setExpandOrCollapse(expand: boolean) {
  expandedAll.value = !expand;
  tableRef.value?.setAllTreeExpand(expand);
}

function handleSearchSubmit(data: Record<string, any>) {
  reload(data);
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
        <DeptSearchForm
          ref="searchFormRef"
          @submit="handleSearchSubmit"
          @reset="handleSearchReset"
        >
          <template #toolbar>
            <Space>
              <a-button
                :icon="h(ImportOutlined)"
                v-access:code="['system:dept:add']"
                @click="handleImport"
              >
                {{ $t('pages.common.import') }}
              </a-button>
              <a-button
                :icon="h(PlusOutlined)"
                type="primary"
                v-access:code="['system:dept:add']"
                @click="handleAdd"
              >
                {{ $t('pages.common.add') }}
              </a-button>
            </Space>
          </template>
        </DeptSearchForm>
        <div class="bg-card flex-1 overflow-hidden rounded-lg">
          <VxeGrid
            ref="tableRef"
            class="pt-0 pb-2"
            v-bind="gridOptions"
            v-on="gridEvents"
          >
            <template #toolbar-left>
              <div class="text-[16px] font-medium">
                {{ $t('pages.system.dept.list') }}
              </div>
              <div class="ml-2 text-[13px] text-[#999]">
                {{ $t('pages.system.dept.treeTip') }}
              </div>
            </template>
            <template #toolbar-right>
              <Space>
                <a-button
                  :icon="h(expandedAll ? MenuUnfoldOutlined : MenuFoldOutlined)"
                  @click="setExpandOrCollapse(expandedAll)"
                >
                  {{
                    expandedAll
                      ? $t('pages.common.expandAll')
                      : $t('pages.common.collapseAll')
                  }}
                </a-button>
              </Space>
            </template>
            <template #action="{ row }">
              <Space>
                <action-button
                  v-access:code="['system:dept:edit']"
                  @click="handleEdit(row)"
                >
                  {{ $t('pages.common.edit') }}
                </action-button>
                <action-button
                  variant="link"
                  color="green"
                  :disabled="row.status !== '0'"
                  v-access:code="['system:dept:add']"
                  @click="handleSubAdd(row)"
                >
                  {{ $t('pages.common.add') }}
                </action-button>
                <Popconfirm
                  placement="left"
                  :title="$t('pages.common.deleteConfirm')"
                  @confirm="handleDelete(row)"
                >
                  <action-button
                    danger
                    v-access:code="['system:dept:remove']"
                    @click.stop=""
                  >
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
    <DeptModal @reload="() => query()" />
    <DeptImportModal @reload="reload" />
  </Page>
</template>
