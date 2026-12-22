<script setup lang="ts">
import type { User } from '@/api/system/user/model';
import type { SearchField } from '@/components/table';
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
  roleAllocatedList,
  roleAuthCancel,
  roleAuthCancelAll,
} from '@/api/system/role';
import { useVbenDrawer } from '@/components';
import { useAccess } from '@/components/access';
import { SearchForm } from '@/components/table';
import {
  resolveQueryFormValues,
  useTableQuery,
  withDefaultVxeGridOptions,
} from '@/components/vxe-table';
import {
  MoreOutlined,
  UserAddOutlined,
  UserDeleteOutlined,
} from '@antdv-next/icons';
import { DictEnum } from '@mud/foundation';
import { useI18n } from '@mud/ui/locales';
import { Dropdown, Empty, Popconfirm, Spin } from 'antdv-next';
import { VxeGrid } from 'vxe-table';

import { emitter } from '../role/mitt';
import { columns } from './data';
import roleAssignDrawer from './role-assign-drawer.vue';

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, number | string>) => string;
};

const searchFormRef = ref<InstanceType<typeof SearchForm>>();

const { hasAccessByCodes } = useAccess();

/** 检索字段：关键词覆盖账号/昵称/手机号，与用户列表口径一致 */
const fields: SearchField[] = [
  {
    label: 'pages.system.user.username',
    name: 'userName',
    placeholder: 'pages.system.roleAssign.keywordPlaceholder',
  },
  {
    label: 'pages.system.user.status',
    name: 'status',
    type: 'select',
    dict: DictEnum.SYS_NORMAL_DISABLE,
  },
];

const roleId = ref('');
const title = ref(t('pages.system.roleAssign.selectRole'));

const tableLoading = ref(false);

const gridOptions = withDefaultVxeGridOptions<User>({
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
  proxyConfig: {
    showLoading: false,
    ajax: {
      query: async ({ page }, formValues) => {
        const values = await resolveQueryFormValues(searchFormRef, formValues);
        tableLoading.value = true;
        try {
          if (roleId.value) {
            return await roleAllocatedList({
              pageNum: page.currentPage,
              pageSize: page.pageSize,
              roleId: roleId.value,
              ...values,
            });
          }
        } finally {
          tableLoading.value = false;
        }
      },
    },
  },
  rowConfig: {
    keyField: 'userId',
  },
  toolbarConfig: {
    slots: {
      buttons: 'toolbar-left',
    },
  },
  id: 'system-role-assign-index',
});

const gridEvents: VxeGridListeners = {
  checkboxAll: syncCheckedRows,
  checkboxChange: syncCheckedRows,
};

const tableRef = useTemplateRef<VxeGridInstance<User>>('tableRef');
const { query, reload } = useTableQuery(
  searchFormRef,
  tableRef,
  syncCheckedRows,
);
const checkedRows = ref<User[]>([]);

const [RoleAssignDrawer, drawerApi] = useVbenDrawer({
  connectedComponent: roleAssignDrawer,
});

function handleAdd() {
  drawerApi.setData({ roleId: roleId.value });
  drawerApi.open();
}

/**
 * 取消授权 一条记录
 */
async function handleAuthCancel(record: User) {
  await roleAuthCancel({ userId: record.userId, roleId: roleId.value });
  await query();
}

/**
 * 批量取消授权
 */
function handleMultipleAuthCancel() {
  const rows = getCheckedRows();
  const ids = rows.map((row: User) => row.userId);
  window.modal.confirm({
    title: t('pages.common.tip'),
    okType: 'danger',
    content: t('pages.system.roleAssign.cancelAuthSelected', {
      count: ids.length,
    }),
    onOk: async () => {
      await roleAuthCancelAll(roleId.value, ids);
      await query();
      tableRef.value?.clearCheckboxRow();
    },
  });
}

function handleSearchSubmit(data: Record<string, any>) {
  reload(data);
}

function handleSearchReset() {
  reload();
}

/** 窄分栏下的次高频操作，统一收进“更多”下拉 */
const moreMenuItems = computed<MenuProps['items']>(() => {
  const items: MenuProps['items'] = [];
  if (hasAccessByCodes(['system:role:edit'])) {
    items.push({
      danger: true,
      disabled: checkedRows.value.length === 0,
      icon: h(UserDeleteOutlined),
      key: 'cancel',
      label: t('pages.system.roleAssign.cancelAuth'),
    });
  }
  return items;
});

/** “更多”下拉菜单动作 */
function handleMoreAction(key: string) {
  if (key === 'cancel') {
    handleMultipleAuthCancel();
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
  ] as User[];
}

function syncCheckedRows() {
  checkedRows.value = getCheckedRows();
}

onMounted(() => {
  emitter.on('rowClick', async (value) => {
    roleId.value = value.roleId;
    title.value = value.roleName;
    await query();
  });
  emitter.on('reset', async () => {
    // 重置后回到"未选择角色"：清空标题、选中项与分页，右栏显示 Empty 而不是空表格
    roleId.value = '';
    title.value = t('pages.system.roleAssign.selectRole');
    checkedRows.value = [];
    tableRef.value?.clearCheckboxRow();
    tableRef.value?.clearCheckboxReserve();
    await reload();
  });
});
onBeforeUnmount(() => {
  emitter.off('rowClick');
  emitter.off('reset');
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
        :fields="fields"
        :keyword="{ placeholder: 'pages.system.roleAssign.keywordPlaceholder' }"
        @submit="handleSearchSubmit"
        @reset="handleSearchReset"
      >
        <template #toolbar>
          <a-button
            :icon="h(UserAddOutlined)"
            :disabled="roleId === ''"
            type="primary"
            v-access:code="['system:role:edit']"
            @click="handleAdd"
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
      </SearchForm>
      <div class="bg-card flex-1 overflow-hidden rounded-lg">
        <div
          v-if="roleId === ''"
          class="flex h-full items-center justify-center"
        >
          <Empty :description="$t('pages.system.roleAssign.selectRole')" />
        </div>
        <VxeGrid
          v-else
          ref="tableRef"
          class="pt-0 pb-2"
          v-bind="gridOptions"
          v-on="gridEvents"
        >
          <template #toolbar-left>
            <div class="text-[16px] font-medium">
              {{ $t('pages.system.roleAssign.listTitle', { role: title }) }}
            </div>
          </template>
          <template #action="{ row }">
            <Popconfirm
              :title="
                $t('pages.system.roleAssign.cancelAuthConfirm', {
                  name: `${row.userName} - ${row.nickName}`,
                })
              "
              placement="left"
              @confirm="handleAuthCancel(row)"
            >
              <action-button
                danger
                v-access:code="['system:role:edit']"
                @click.stop=""
              >
                {{ $t('pages.common.cancel') }}
              </action-button>
            </Popconfirm>
          </template>
          <template #loading>
            <Spin :spinning="true" size="large" />
          </template>
        </VxeGrid>
      </div>
    </div>
    <RoleAssignDrawer @reload="() => query()" />
  </Spin>
</template>
