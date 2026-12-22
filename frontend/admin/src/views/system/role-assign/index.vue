<script setup lang="ts">
import type { User } from '@/api/system/user/model';
import type { SearchField } from '@/components/table';
import type { VxeGridInstance } from 'vxe-table';

import { h, onBeforeUnmount, onMounted, ref, useTemplateRef } from 'vue';

import { roleAllocatedList, roleAuthCancel } from '@/api/system/role';
import { useVbenDrawer } from '@/components';
import { SearchForm } from '@/components/table';
import {
  resolveQueryFormValues,
  useTableQuery,
  withDefaultVxeGridOptions,
} from '@/components/vxe-table';
import { UserAddOutlined } from '@antdv-next/icons';
import { DictEnum } from '@mud/foundation';
import { useI18n } from '@mud/ui/locales';
import { Empty, Popconfirm, Spin } from 'antdv-next';
import { VxeGrid } from 'vxe-table';

import { emitter } from '../role/mitt';
import { columns } from './data';
import roleAssignDrawer from './role-assign-drawer.vue';

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, number | string>) => string;
};

const searchFormRef = ref<InstanceType<typeof SearchForm>>();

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

const tableRef = useTemplateRef<VxeGridInstance<User>>('tableRef');
const { query, reload } = useTableQuery(searchFormRef, tableRef);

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

function handleSearchSubmit(data: Record<string, any>) {
  reload(data);
}

function handleSearchReset() {
  reload();
}

onMounted(() => {
  emitter.on('rowClick', async (value) => {
    roleId.value = value.roleId;
    title.value = value.roleName;
    await query();
  });
  emitter.on('reset', async () => {
    // 重置后回到"未选择角色"：清空标题与分页，右栏显示 Empty 而不是空表格
    roleId.value = '';
    title.value = t('pages.system.roleAssign.selectRole');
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
        advanced-mode="popover"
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
        </template>
      </SearchForm>
      <div class="bg-card flex-1 overflow-hidden rounded-lg">
        <div
          v-if="roleId === ''"
          class="flex h-full items-center justify-center"
        >
          <Empty :description="$t('pages.system.roleAssign.selectRole')" />
        </div>
        <VxeGrid v-else ref="tableRef" class="pt-0 pb-2" v-bind="gridOptions">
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
                {{ $t('pages.system.roleAssign.cancelAuth') }}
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
