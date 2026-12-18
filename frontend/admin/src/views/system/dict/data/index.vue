<script setup lang="ts">
import type { PageQuery } from '@/api/common';
import type { DictData } from '@/api/system/dict/dict-data-model';
import type { MenuProps } from 'antdv-next';
import type { VxeGridInstance, VxeGridListeners } from 'vxe-table';

import {
  computed,
  h,
  onBeforeUnmount,
  onMounted,
  ref,
  useTemplateRef,
} from 'vue';

import {
  dictDataExport,
  dictDataList,
  dictDataRemove,
} from '@/api/system/dict/dict-data';
import { useVbenModal } from '@/components';
import { useAccess } from '@/components/access';
import { SearchForm } from '@/components/table';
import {
  resolveQueryFormValues,
  useTableQuery,
  withDefaultVxeGridOptions,
} from '@/components/vxe-table';
import { $t } from '@/locales';
import { useDictStore } from '@/stores/dict';
import { useBlobExport } from '@/utils/file/export';
import {
  DeleteOutlined,
  DownloadOutlined,
  MoreOutlined,
  PlusOutlined,
} from '@antdv-next/icons';
import { isRegisteredDictType } from '@mud/foundation';
import { Dropdown, Popconfirm, Space, Spin } from 'antdv-next';
import { VxeGrid } from 'vxe-table';

import { emitter } from '../mitt';
import { columns } from './data';
import dictDataModal from './dict-data-modal.vue';

const dictType = ref('');

const searchFormRef = ref<InstanceType<typeof SearchForm>>();

const { hasAccessByCodes } = useAccess();

const tableLoading = ref(false);

const gridOptions = withDefaultVxeGridOptions<DictData>({
  checkboxConfig: {
    // 高亮
    highlight: true,
    // 翻页时保留选中状态
    reserve: true,
    // 点击行选中
    // trigger: 'row',
  },
  columns,
  height: 'auto',
  keepSource: true,
  pagerConfig: {},
  // 长文本（如字典键值）溢出时以 tooltip 完整展示，避免被省略号截断
  showOverflow: 'tooltip',
  proxyConfig: {
    showLoading: false,
    ajax: {
      query: async ({ page }, formValues) => {
        // 未选择字典类型时不查全量，避免右侧展示混杂类型的数据
        if (!dictType.value) {
          return { rows: [], total: 0 };
        }
        const values = await resolveQueryFormValues(searchFormRef, formValues);
        tableLoading.value = true;
        try {
          const params: PageQuery = {
            pageNum: page.currentPage,
            pageSize: page.pageSize,
            ...values,
            dictType: dictType.value,
          };

          return await dictDataList(params);
        } finally {
          tableLoading.value = false;
        }
      },
    },
  },
  rowConfig: {
    keyField: 'dictCode',
  },
  toolbarConfig: {
    slots: {
      buttons: 'toolbar-left',
    },
  },
  id: 'system-dict-data-index',
});

const tableRef = useTemplateRef<VxeGridInstance<DictData>>('tableRef');
const { query, reload } = useTableQuery(
  searchFormRef,
  tableRef,
  syncCheckedRows,
);
const checkedRows = ref<DictData[]>([]);

const gridEvents: VxeGridListeners = {
  checkboxAll: syncCheckedRows,
  checkboxChange: syncCheckedRows,
};

const [DictDataModal, modalApi] = useVbenModal({
  connectedComponent: dictDataModal,
});

function handleAdd() {
  modalApi.setData({ dictType: dictType.value });
  modalApi.open();
}

async function handleEdit(record: DictData) {
  modalApi.setData({
    dictType: dictType.value,
    dictCode: record.dictCode,
  });
  modalApi.open();
}

/** 已登记类型的字典值是协议真值，禁止删除 */
function isProtected(row: DictData) {
  return isRegisteredDictType(row.dictType ?? dictType.value);
}

async function handleDelete(row: DictData) {
  if (isProtected(row)) {
    window.modal.warning({
      title: $t('pages.common.tip'),
      content: $t('pages.system.dict.data.deleteRegisteredTip'),
    });
    return;
  }
  await dictDataRemove([row.dictCode]);
  useDictStore().invalidateDict(row.dictType ?? dictType.value);
  // 取消该行选中状态，避免 reserve 记录残留
  tableRef.value?.setCheckboxRow(row, false);
  await refreshAfterMutation();
}

/** 右栏发生增删改后刷新明细，并通知左栏同步类型行的数据条数 */
async function refreshAfterMutation() {
  await query();
  emitter.emit('dataChanged');
}

function handleMultiDelete() {
  const rows = getCheckedRows();
  // 与单删一致：选中项中只要包含已登记类型的字典值即整体中止，保护协议真值
  if (rows.some(isProtected)) {
    window.modal.warning({
      title: $t('pages.common.tip'),
      content: $t('pages.system.dict.data.deleteRegisteredTip'),
    });
    return;
  }
  const ids = rows.map((row: DictData) => row.dictCode);
  window.modal.confirm({
    title: $t('pages.common.tip'),
    okType: 'danger',
    content: $t('pages.common.deleteSelected', { count: ids.length }),
    onOk: async () => {
      await dictDataRemove(ids);
      // 清除所有选中状态，避免 reserve 记录残留
      tableRef.value?.clearCheckboxRow();
      tableRef.value?.clearCheckboxReserve();
      useDictStore().invalidateDict(dictType.value);
      await refreshAfterMutation();
    },
  });
}

const { exportBlob, exportLoading, buildExportFileName } =
  useBlobExport(dictDataExport);
async function handleExport() {
  // 构建表单请求参数
  const formValues: Record<string, any> =
    searchFormRef.value?.getValues() ?? {};
  formValues.dictType = dictType.value;
  // 文件名
  const fileName = buildExportFileName(
    $t('pages.system.dict.data.exportFileName'),
  );
  exportBlob({ data: formValues, fileName });
}

/** 窄分栏下的次级操作，统一收进“更多”下拉 */
const moreMenuItems = computed<MenuProps['items']>(() => {
  const items: MenuProps['items'] = [];
  if (hasAccessByCodes(['system:dict:export'])) {
    items.push({
      disabled: exportLoading.value,
      icon: h(DownloadOutlined),
      key: 'export',
      label: $t('pages.common.export'),
    });
  }
  if (hasAccessByCodes(['system:dict:remove'])) {
    items.push({
      danger: true,
      disabled: checkedRows.value.length === 0,
      icon: h(DeleteOutlined),
      key: 'delete',
      label: $t('pages.common.delete'),
    });
  }
  return items;
});

onMounted(() => {
  emitter.on('rowClick', async (value) => {
    dictType.value = value;
    // 切换类型回到第一页，避免停留在旧类型的页码上显示空数据
    await reload();
  });
  emitter.on('reset', async () => {
    dictType.value = '';
    await reload();
  });
});
onBeforeUnmount(() => {
  emitter.off('rowClick');
  emitter.off('reset');
});

function handleSearchSubmit(data: Record<string, any>) {
  reload(data);
}

function handleSearchReset() {
  searchFormRef.value?.resetFields();
  reload();
}

/** “更多”下拉菜单动作 */
function handleMoreAction(key: string) {
  switch (key) {
    case 'delete': {
      handleMultiDelete();
      break;
    }
    case 'export': {
      handleExport();
      break;
    }
  }
}

function getCheckedRows() {
  const table = tableRef.value;
  if (!table) {
    return [];
  }
  return [
    ...table.getCheckboxRecords(),
    ...table.getCheckboxReserveRecords(),
  ] as DictData[];
}

function syncCheckedRows() {
  checkedRows.value = getCheckedRows();
}
</script>

<template>
  <Spin
    :styles="{ root: { height: '100%' }, container: { height: '100%' } }"
    :spinning="tableLoading"
    size="large"
    :delay="300"
  >
    <div class="flex h-full flex-col gap-3">
      <SearchForm
        ref="searchFormRef"
        compact
        :fields="[]"
        @submit="handleSearchSubmit"
        @reset="handleSearchReset"
      >
        <template #toolbar>
          <a-button
            :disabled="dictType === ''"
            :icon="h(PlusOutlined)"
            type="primary"
            v-access:code="['system:dict:add']"
            @click="handleAdd"
          >
            {{ $t('pages.common.add') }}
          </a-button>
          <Dropdown
            v-if="moreMenuItems?.length"
            :menu="{
              items: moreMenuItems,
              onClick: (info) => handleMoreAction(info.key),
            }"
            :trigger="['click']"
          >
            <a-button :icon="h(MoreOutlined)">
              {{ $t('pages.common.more') }}
            </a-button>
          </Dropdown>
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
              {{ $t('pages.system.dict.data.list') }}
            </div>
          </template>
          <template #empty>
            <div class="text-muted-foreground py-10">
              {{
                dictType
                  ? $t('common.noData')
                  : $t('pages.system.dict.data.selectTypeTip')
              }}
            </div>
          </template>
          <template #action="{ row }">
            <Space>
              <action-button
                v-access:code="['system:dict:edit']"
                @click="handleEdit(row)"
              >
                {{ $t('pages.common.edit') }}
              </action-button>
              <!-- 这里数据会不一致 必须加key标识 -->
              <Popconfirm
                :key="row.dictCode"
                placement="left"
                :title="$t('pages.common.deleteConfirm')"
                @confirm="handleDelete(row)"
              >
                <action-button
                  danger
                  v-access:code="['system:dict:remove']"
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
      <DictDataModal @reload="refreshAfterMutation" />
    </div>
  </Spin>
</template>
