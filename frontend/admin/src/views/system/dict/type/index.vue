<script setup lang="ts">
import type { DictType } from '@/api/system/dict/dict-type-model';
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
  dictTypeExport,
  dictTypeList,
  dictTypeRemove,
  refreshDictTypeCache,
} from '@/api/system/dict/dict-type';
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
  MenuFoldOutlined,
  MoreOutlined,
  PlusOutlined,
  SyncOutlined,
} from '@antdv-next/icons';
import { isRegisteredDictType } from '@mud/foundation';
import { Dropdown, Popconfirm, Space, Spin } from 'antdv-next';
import { VxeGrid } from 'vxe-table';

import { emitter } from '../mitt';
import { columns } from './data';
import dictTypeModal from './dict-type-modal.vue';

const emit = defineEmits<{ toggleCollapse: [] }>();

const searchFormRef = ref<InstanceType<typeof SearchForm>>();

const { hasAccessByCodes } = useAccess();

const tableLoading = ref(false);

const gridOptions = withDefaultVxeGridOptions<DictType>({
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
  // 左栏较窄，分页精简为单行：总条数 + 每页条数 + 上下页 + 页码
  pagerConfig: {
    layouts: ['Total', 'Sizes', 'PrevPage', 'Number', 'NextPage'],
  },
  proxyConfig: {
    showLoading: false,
    ajax: {
      query: async ({ page }, formValues) => {
        const values = await resolveQueryFormValues(searchFormRef, formValues);
        tableLoading.value = true;
        try {
          return await dictTypeList({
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
    keyField: 'dictId',
    // 高亮当前行
    isCurrent: true,
  },
  toolbarConfig: {
    slots: {
      buttons: 'toolbar-left',
    },
  },
  id: 'system-dict-type-index',
  rowClassName: 'hover:cursor-pointer',
});

const lastDictType = ref('');

const tableRef = useTemplateRef<VxeGridInstance<DictType>>('tableRef');
const { query, reload } = useTableQuery(
  searchFormRef,
  tableRef,
  syncCheckedRows,
);
const checkedRows = ref<DictType[]>([]);

const gridEvents: VxeGridListeners = {
  checkboxAll: syncCheckedRows,
  checkboxChange: syncCheckedRows,
  cellClick: (e) => {
    const { row } = e;
    if (lastDictType.value === row.dictType) {
      return;
    }
    emitter.emit('rowClick', row.dictType);
    lastDictType.value = row.dictType;
  },
};

const [DictTypeModal, modalApi] = useVbenModal({
  connectedComponent: dictTypeModal,
});

function handleAdd() {
  modalApi.setData({});
  modalApi.open();
}

async function handleEdit(record: DictType) {
  modalApi.setData({ id: record.dictId });
  modalApi.open();
}

/** 已登记类型为协议真值，禁止删除键值类型 */
function isProtected(row: DictType) {
  return isRegisteredDictType(row.dictType ?? '');
}

async function handleDelete(row: DictType) {
  if (isProtected(row)) {
    window.modal.warning({
      title: $t('pages.common.tip'),
      content: $t('pages.system.dict.type.deleteRegisteredTip'),
    });
    return;
  }
  await dictTypeRemove([row.dictId]);
  useDictStore().resetCache();
  // 取消该行选中状态，避免 reserve 记录残留
  tableRef.value?.setCheckboxRow(row, false);
  await query();
}

function handleMultiDelete() {
  const rows = getCheckedRows();
  // 与单删一致：选中项中只要包含已登记类型即整体中止，避免部分删除造成键值口径漂移
  if (rows.some(isProtected)) {
    window.modal.warning({
      title: $t('pages.common.tip'),
      content: $t('pages.system.dict.type.deleteRegisteredTip'),
    });
    return;
  }
  const ids = rows.map((row: DictType) => row.dictId);
  window.modal.confirm({
    title: $t('pages.common.tip'),
    okType: 'danger',
    content: $t('pages.common.deleteSelected', { count: ids.length }),
    onOk: async () => {
      await dictTypeRemove(ids);
      // 清除所有选中状态，避免 reserve 记录残留
      tableRef.value?.clearCheckboxRow();
      tableRef.value?.clearCheckboxReserve();
      useDictStore().resetCache();
      await query();
    },
  });
}

function handleSearchSubmit(data: Record<string, any>) {
  reload(data);
}

function handleSearchReset() {
  emitter.emit('reset');
  reload();
}

async function handleRefreshCache() {
  await refreshDictTypeCache();
  useDictStore().resetCache();
  await query();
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
    case 'refresh': {
      window.modal.confirm({
        title: $t('pages.system.dict.type.refreshCacheConfirm'),
        onOk: handleRefreshCache,
      });
      break;
    }
  }
}

const { exportBlob, exportLoading, buildExportFileName } =
  useBlobExport(dictTypeExport);
async function handleExport() {
  // 构建表单请求参数
  const formValues = searchFormRef.value?.getValues() ?? {};
  // 文件名
  const fileName = buildExportFileName(
    $t('pages.system.dict.type.exportFileName'),
  );
  exportBlob({ data: formValues, fileName });
}

/** 窄分栏下的次级操作，统一收进“更多”下拉 */
const moreMenuItems = computed<MenuProps['items']>(() => {
  const items: MenuProps['items'] = [];
  if (hasAccessByCodes(['system:dict:edit'])) {
    items.push({
      icon: h(SyncOutlined),
      key: 'refresh',
      label: $t('pages.system.dict.type.refreshCache'),
    });
  }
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

function getCheckedRows() {
  const table = tableRef.value;
  if (!table) {
    return [];
  }
  return [
    ...table.getCheckboxRecords(),
    ...table.getCheckboxReserveRecords(),
  ] as DictType[];
}

function syncCheckedRows() {
  checkedRows.value = getCheckedRows();
}

/** 右栏字典数据增删改后刷新当前页，保持类型行的数据条数及时更新 */
function handleDataChanged() {
  query();
}

onMounted(() => {
  emitter.on('dataChanged', handleDataChanged);
});
onBeforeUnmount(() => {
  emitter.off('dataChanged', handleDataChanged);
});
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
            <div class="flex items-center gap-2">
              <span class="text-[16px] font-medium">
                {{ $t('pages.system.dict.type.list') }}
              </span>
              <a-button
                class="hidden lg:inline-flex"
                :icon="h(MenuFoldOutlined)"
                :title="$t('pages.common.collapse')"
                size="small"
                type="text"
                @click="emit('toggleCollapse')"
              />
            </div>
          </template>
          <template #action="{ row }">
            <Space>
              <action-button
                v-access:code="['system:dict:edit']"
                @click.stop="handleEdit(row)"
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
      <DictTypeModal @reload="() => query()" />
    </div>
  </Spin>
</template>

<style>
div#dict-type {
  .vxe-body--row {
    &.row--current {
      /* 选中行bold */
      @apply font-semibold;
    }
  }
}
</style>
