<script setup lang="ts">
import type { Role } from '@/api/system/role/model';
import type { MenuProps, SwitchProps } from 'antdv-next';
import type { VxeGridInstance, VxeGridListeners } from 'vxe-table';

import { computed, h, ref, useTemplateRef } from 'vue';

import {
  roleChangeStatus,
  roleExport,
  roleExportPdf,
  roleList,
  roleRemove,
} from '@/api/system/role';
import { useVbenModal } from '@/components';
import { useAccess } from '@/components/access';
import { ApiSwitch } from '@/components/global';
import {
  resolveQueryFormValues,
  useTableQuery,
  withDefaultVxeGridOptions,
} from '@/components/vxe-table';
import { $t } from '@/locales';
import { useBlobExport } from '@/utils/file/export';
import {
  DeleteOutlined,
  DownloadOutlined,
  MoreOutlined,
  PlusOutlined,
  UsergroupAddOutlined,
} from '@antdv-next/icons';
import {
  EnableStatus,
  SUPERADMIN_ROLE_ID,
  SUPERADMIN_ROLE_KEY,
} from '@mud/foundation';
import { useI18n } from '@mud/ui/locales';
import { Dropdown, Popconfirm, Space, Spin } from 'antdv-next';
import { VxeGrid } from 'vxe-table';

import { columns } from './data';
import { emitter } from './mitt';
import roleAuthModal from './role-auth-modal.vue';
import roleModal from './role-modal.vue';
import RoleSearchForm from './role-search.vue';

const emit = defineEmits<{ openAuthUser: [] }>();

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, number | string>) => string;
};

const searchFormRef = ref<InstanceType<typeof RoleSearchForm>>();

const tableLoading = ref(false);

const gridOptions = withDefaultVxeGridOptions<Role>({
  checkboxConfig: {
    // 高亮
    highlight: true,
    // 翻页时保留选中状态
    reserve: true,
    // 点击行选中
    // trigger: 'row',
    checkMethod: ({ row }) => row.roleId !== SUPERADMIN_ROLE_ID,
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
          return await roleList({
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
    keyField: 'roleId',
    // 高亮当前行
    isCurrent: true,
  },
  toolbarConfig: {
    slots: {
      buttons: 'toolbar-left',
    },
  },
  id: 'system-role-index',
  rowClassName: 'hover:cursor-pointer',
});
const lastRoleId = ref('');
const gridEvents: VxeGridListeners = {
  checkboxAll: syncCheckedRows,
  checkboxChange: syncCheckedRows,
  cellClick: (e) => {
    const { row } = e;
    if (row.roleKey === SUPERADMIN_ROLE_KEY) {
      window.message.error({
        content: t('pages.system.role.roleNotAllowAuth'),
      });
      return;
    } else if (lastRoleId.value === row.roleId) {
      return;
    }
    emitter.emit('rowClick', row);
    lastRoleId.value = row.roleId;
  },
};

const tableRef = useTemplateRef<VxeGridInstance<Role>>('tableRef');
const { query, reload } = useTableQuery(
  searchFormRef,
  tableRef,
  syncCheckedRows,
);
const checkedRows = ref<Role[]>([]);

const [RoleModal, roleModalApi] = useVbenModal({
  connectedComponent: roleModal,
});

function handleAdd() {
  roleModalApi.setData({});
  roleModalApi.open();
}

async function handleEdit(record: Role) {
  roleModalApi.setData({ id: record.roleId });
  roleModalApi.open();
}

async function handleDelete(row: Role) {
  await roleRemove([row.roleId]);
  // 取消该行选中状态，避免 reserve 记录残留
  tableRef.value?.setCheckboxRow(row, false);
  await query();
}

function handleMultiDelete() {
  const rows = getCheckedRows();
  const ids = rows.map((row: Role) => row.roleId);
  window.modal.confirm({
    title: t('pages.common.tip'),
    okType: 'danger',
    content: t('pages.common.deleteSelected', { count: ids.length }),
    onOk: async () => {
      await roleRemove(ids);
      // 清除所有选中状态，避免 reserve 记录残留
      tableRef.value?.clearCheckboxRow();
      tableRef.value?.clearCheckboxReserve();
      await query();
    },
  });
}

const { hasAccessByCodes } = useAccess();

const [RoleAuthModal, authModalApi] = useVbenModal({
  connectedComponent: roleAuthModal,
});

function handleAuthEdit(record: Role) {
  authModalApi.setData({ id: record.roleId });
  authModalApi.open();
}

async function handleChangeStatus(checked: SwitchProps['checked'], row: Role) {
  await roleChangeStatus({
    roleId: row.roleId,
    status: checked ? EnableStatus.Enable : EnableStatus.Disable,
  });
}

const { exportBlob, exportLoading, buildExportFileName } =
  useBlobExport(roleExport);
async function handleExport() {
  // 筛选条件与列表同形状（含 params[beginTime]），由 commonExport 走 query
  const formValues = (await searchFormRef.value?.getValues()) ?? {};
  const fileName = buildExportFileName(t('pages.system.role.exportName'));
  exportBlob({ data: formValues, fileName });
}

const {
  exportBlob: exportPdfBlob,
  exportLoading: exportPdfLoading,
  buildExportFileName: buildPdfExportFileName,
} = useBlobExport(roleExportPdf);
async function handleExportPdf() {
  const formValues = (await searchFormRef.value?.getValues()) ?? {};
  const fileName = buildPdfExportFileName(
    t('pages.system.role.exportName'),
    'pdf',
  );
  exportPdfBlob({ data: formValues, fileName });
}

function handleSearchSubmit(data: Record<string, any>) {
  reload(data);
}

function handleSearchReset() {
  // 重置后右栏回到"请选择角色"：清空联动记录并通知右栏，避免再点同一行右侧不刷新
  lastRoleId.value = '';
  emitter.emit('reset');
  reload();
}

/** 窄分栏下的次级操作，统一收进“更多”下拉 */
const moreMenuItems = computed<MenuProps['items']>(() => {
  const items: MenuProps['items'] = [];
  if (hasAccessByCodes(['system:role:export'])) {
    items.push({
      disabled: exportLoading.value,
      icon: h(DownloadOutlined),
      key: 'export',
      label: $t('pages.common.export'),
    });
    items.push({
      disabled: exportPdfLoading.value,
      icon: h(DownloadOutlined),
      key: 'exportPdf',
      label: $t('pages.common.exportPdf'),
    });
  }
  if (hasAccessByCodes(['system:role:remove'])) {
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
    case 'exportPdf': {
      handleExportPdf();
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
  ] as Role[];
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
      <RoleSearchForm
        ref="searchFormRef"
        compact
        @submit="handleSearchSubmit"
        @reset="handleSearchReset"
      >
        <template #toolbar>
          <a-button
            :icon="h(PlusOutlined)"
            type="primary"
            v-access:code="['system:role:add']"
            @click="handleAdd"
          >
            {{ $t('pages.common.add') }}
          </a-button>
          <a-button
            class="xl:hidden"
            :icon="h(UsergroupAddOutlined)"
            @click="emit('openAuthUser')"
          >
            {{ $t('pages.system.roleAssign.authorizeUsers') }}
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
      </RoleSearchForm>
      <div class="bg-card flex-1 overflow-hidden rounded-lg">
        <VxeGrid
          ref="tableRef"
          class="pt-0 pb-2"
          v-bind="gridOptions"
          v-on="gridEvents"
        >
          <template #toolbar-left>
            <div class="text-[16px] font-medium">
              {{ $t('pages.system.role.list') }}
            </div>
            <div class="ml-2 text-[13px] text-[#999]">
              {{ $t('pages.system.role.listTip') }}
            </div>
            <div class="ml-2 text-[13px] text-[#999]">
              {{ $t('pages.system.role.selectionTip') }}
            </div>
          </template>
          <template #status="{ row }">
            <ApiSwitch
              :value="row.status === EnableStatus.Enable"
              :api="(checked) => handleChangeStatus(checked, row)"
              :disabled="
                row.roleId === SUPERADMIN_ROLE_ID ||
                !hasAccessByCodes(['system:role:edit'])
              "
              @reload="() => query()"
            />
          </template>
          <template #action="{ row }">
            <template v-if="!row.superAdmin">
              <Space>
                <action-button
                  v-access:code="['system:role:edit']"
                  @click.stop="handleEdit(row)"
                >
                  {{ $t('pages.common.edit') }}
                </action-button>
                <action-button
                  v-access:code="['system:role:edit']"
                  @click.stop="handleAuthEdit(row)"
                >
                  {{ $t('pages.system.role.permission') }}
                </action-button>
                <Popconfirm
                  placement="left"
                  :title="$t('pages.common.deleteConfirm')"
                  @confirm="handleDelete(row)"
                >
                  <action-button
                    danger
                    v-access:code="['system:role:remove']"
                    @click.stop=""
                  >
                    {{ $t('pages.common.delete') }}
                  </action-button>
                </Popconfirm>
              </Space>
            </template>
          </template>
          <template #loading>
            <Spin :spinning="true" size="large" />
          </template>
        </VxeGrid>
      </div>
    </div>
    <RoleModal @reload="() => query()" />
    <RoleAuthModal @reload="() => query()" />
  </Spin>
</template>
