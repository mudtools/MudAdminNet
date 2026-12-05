<script setup lang="ts">
import type { Post } from '@/api/system/post/model';
import type { SearchField } from '@/components/table';
import type { VxeGridInstance, VxeGridListeners } from 'vxe-table';

import { h, ref, useTemplateRef } from 'vue';

import {
  postDeptTreeSelect,
  postExport,
  postExportPdf,
  postList,
  postRemove,
} from '@/api/system/post';
import { ExportButton, Page, useVbenModal } from '@/components';
import { SearchForm } from '@/components/table';
import {
  resolveQueryFormValues,
  useTableQuery,
  withDefaultVxeGridOptions,
} from '@/components/vxe-table';
import { $t } from '@/locales';
import DeptTree from '@/views/system/user/dept-tree.vue';
import { DeleteOutlined, PlusOutlined } from '@antdv-next/icons';
import { DictEnum } from '@mud/foundation';
import { Popconfirm, Space, Spin } from 'antdv-next';
import { VxeGrid } from 'vxe-table';

import { columns } from './data';
import postModal from './post-modal.vue';

// 左边部门用
const selectDeptId = ref<string[]>([]);

const searchFormRef = ref<InstanceType<typeof SearchForm>>();
const searchFields: SearchField[] = [
  {
    label: 'pages.common.status',
    name: 'status',
    type: 'select',
    dict: DictEnum.SYS_NORMAL_DISABLE,
  },
];
// 缓存最近一次搜索参数，部门树切换时重新查询用
const currentSearchParams = ref<Record<string, any>>({});

const tableLoading = ref(false);

const gridOptions = withDefaultVxeGridOptions<Post>({
  checkboxConfig: {
    // 高亮
    highlight: true,
    // 翻页时保留选中状态
    reserve: true,
    trigger: 'cell',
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
        tableLoading.value = true;
        try {
          // 部门树选择处理
          if (selectDeptId.value.length === 1) {
            values.belongDeptId = selectDeptId.value[0];
          } else {
            Reflect.deleteProperty(values, 'belongDeptId');
          }

          return await postList({
            pageNum: page.currentPage,
            pageSize: page.pageSize,
            ...values,
          });
        } finally {
          tableLoading.value = false;
        }
      },
    },
  },
  rowConfig: {
    keyField: 'postId',
  },
  toolbarConfig: {
    slots: {
      buttons: 'toolbar-left',
    },
  },
  id: 'system-post-index',
});

const tableRef = useTemplateRef<VxeGridInstance<Post>>('tableRef');
const { query, reload } = useTableQuery(
  searchFormRef,
  tableRef,
  syncCheckedRows,
);
const checkedRows = ref<Post[]>([]);

const gridEvents: VxeGridListeners = {
  checkboxAll: syncCheckedRows,
  checkboxChange: syncCheckedRows,
};

const [PostModal, modalApi] = useVbenModal({
  connectedComponent: postModal,
});

function handleAdd() {
  modalApi.setData({});
  modalApi.open();
}

async function handleEdit(record: Post) {
  modalApi.setData({ id: record.postId });
  modalApi.open();
}

async function handleDelete(row: Post) {
  await postRemove([row.postId]);
  // 取消该行选中状态，避免 reserve 记录残留
  tableRef.value?.setCheckboxRow(row, false);
  await query();
}

function handleMultiDelete() {
  const rows = getCheckedRows();
  const ids = rows.map((row: Post) => row.postId);
  window.modal.confirm({
    title: $t('pages.common.tip'),
    okType: 'danger',
    content: $t('pages.common.deleteSelected', { count: ids.length }),
    onOk: async () => {
      await postRemove(ids);
      // 清除所有选中状态，避免 reserve 记录残留
      tableRef.value?.clearCheckboxRow();
      tableRef.value?.clearCheckboxReserve();
      await query();
    },
  });
}

async function buildExportParams() {
  return (await searchFormRef.value?.getValues()) ?? {};
}

function handleSearchSubmit(data: Record<string, any>) {
  currentSearchParams.value = data;
  reload(data);
}

function handleSearchReset() {
  currentSearchParams.value = {};
  selectDeptId.value = [];
  reload();
}

function handleDeptSelect(keys: string[]) {
  selectDeptId.value = keys;
  reload(currentSearchParams.value);
}

function getCheckedRows() {
  const table = tableRef.value;
  if (!table) {
    return [];
  }
  return [
    ...table.getCheckboxRecords(),
    ...table.getCheckboxReserveRecords(),
  ] as Post[];
}

function syncCheckedRows() {
  checkedRows.value = getCheckedRows();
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
      <div class="flex h-full gap-3">
        <DeptTree
          :api="postDeptTreeSelect"
          v-model:select-dept-id="selectDeptId"
          class="w-[260px]"
          @reload="() => reload()"
          @select="handleDeptSelect"
        />
        <div class="flex flex-1 flex-col gap-3 overflow-hidden">
          <SearchForm
            ref="searchFormRef"
            :fields="searchFields"
            @submit="handleSearchSubmit"
            @reset="handleSearchReset"
          >
            <template #toolbar>
              <Space>
                <a-button
                  :icon="h(PlusOutlined)"
                  type="primary"
                  v-access:code="['system:post:add']"
                  @click="handleAdd"
                >
                  {{ $t('pages.common.add') }}
                </a-button>
                <ExportButton
                  :api="postExport"
                  :file-name="$t('pages.system.post.exportFileName')"
                  :permission="['system:post:export']"
                  :params="buildExportParams"
                />
                <ExportButton
                  :api="postExportPdf"
                  extension="pdf"
                  :file-name="$t('pages.system.post.exportFileName')"
                  :permission="['system:post:export']"
                  :params="buildExportParams"
                  :text="$t('pages.common.exportPdf')"
                />
                <a-button
                  :icon="h(DeleteOutlined)"
                  :disabled="checkedRows.length === 0"
                  danger
                  type="primary"
                  v-access:code="['system:post:remove']"
                  @click="handleMultiDelete"
                >
                  {{ $t('pages.common.delete') }}
                </a-button>
              </Space>
            </template>
          </SearchForm>
          <div class="bg-card flex-1 overflow-hidden rounded-lg">
            <VxeGrid
              ref="tableRef"
              class="pt-0 pb-2"
              v-bind="gridOptions"
              v-on="gridEvents"
            >
              <template #toolbar-left>
                <div class="text-[16px] font-medium">
                  {{ $t('pages.system.post.list') }}
                </div>
              </template>
              <template #action="{ row }">
                <Space>
                  <action-button
                    v-access:code="['system:post:edit']"
                    @click="handleEdit(row)"
                  >
                    {{ $t('pages.common.edit') }}
                  </action-button>
                  <Popconfirm
                    placement="left"
                    :title="$t('pages.common.deleteConfirm')"
                    @confirm="handleDelete(row)"
                  >
                    <action-button
                      danger
                      v-access:code="['system:post:remove']"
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
      </div>
    </Spin>
    <PostModal @reload="() => query()" />
  </Page>
</template>
