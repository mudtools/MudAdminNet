<script setup lang="ts">
import type { BusinessApp } from '@/api/system/business-app/model';
import type { VxeGridInstance, VxeGridListeners } from 'vxe-table';

import { computed, h, ref, useTemplateRef } from 'vue';

import {
  businessAppList,
  businessAppOffline,
  businessAppPublish,
  businessAppRemove,
} from '@/api/system/business-app';
import { userList } from '@/api/system/user';
import { Page, useVbenModal } from '@/components';
import {
  resolveQueryFormValues,
  useTableQuery,
  withDefaultVxeGridOptions,
} from '@/components/vxe-table';
import { DeleteOutlined, PlusOutlined } from '@antdv-next/icons';
import { useI18n } from '@mud/ui/locales';
import { Popconfirm, Space, Spin, Tag, Tooltip } from 'antdv-next';
import { VxeGrid } from 'vxe-table';

import AppModal from './app-modal.vue';
import BusinessAppSearch from './business-app-search.vue';
import { canDeleteBusinessApp, columns, summarizeScopes } from './data';
import MenusModal from './menus-modal.vue';

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

const searchFormRef = ref<InstanceType<typeof BusinessAppSearch>>();
const tableLoading = ref(false);
const ownerNames = ref<Record<string, string>>({});

const gridOptions = withDefaultVxeGridOptions<BusinessApp>({
  checkboxConfig: {
    checkMethod: ({ row }) => canDeleteBusinessApp(row as BusinessApp),
    highlight: true,
    reserve: true,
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
          const result = await businessAppList({
            pageNum: page.currentPage,
            pageSize: page.pageSize,
            ...values,
          });
          await loadOwnerNames(result.rows ?? []);
          return result;
        } finally {
          tableLoading.value = false;
        }
      },
    },
  },
  rowConfig: { keyField: 'id' },
  toolbarConfig: { slots: { buttons: 'toolbar-left' } },
  id: 'system-business-app-index',
});

async function loadOwnerNames(rows: BusinessApp[]) {
  const ids = [
    ...new Set(
      rows
        .map((row) => String(row.ownerUserId ?? ''))
        .filter((id) => /^[1-9]\d*$/.test(id)),
    ),
  ];
  if (ids.length === 0) {
    return;
  }
  const batches: string[][] = [];
  for (let index = 0; index < ids.length; index += 100) {
    batches.push(ids.slice(index, index + 100));
  }
  const results = await Promise.all(
    batches.map((batch) =>
      userList({
        pageNum: 1,
        pageSize: batch.length,
        userIds: batch.join(','),
      }),
    ),
  );
  const names = { ...ownerNames.value };
  for (const result of results) {
    for (const user of result.rows ?? []) {
      names[String(user.userId)] =
        user.nickName || user.userName || `#${user.userId}`;
    }
  }
  ownerNames.value = names;
}

const tableRef = useTemplateRef<VxeGridInstance<BusinessApp>>('tableRef');
const checkedRows = ref<BusinessApp[]>([]);
const canBatchDelete = computed(
  () =>
    checkedRows.value.length > 0 &&
    checkedRows.value.every(canDeleteBusinessApp),
);
const { query, reload } = useTableQuery(searchFormRef, tableRef, () => {
  checkedRows.value = getCheckedRows();
});

const gridEvents: VxeGridListeners = {
  checkboxAll: () => {
    checkedRows.value = getCheckedRows();
  },
  checkboxChange: () => {
    checkedRows.value = getCheckedRows();
  },
};

const [AppFormModal, appModalApi] = useVbenModal({
  connectedComponent: AppModal,
});
const [MenusFormModal, menusModalApi] = useVbenModal({
  connectedComponent: MenusModal,
});

function handleAdd() {
  appModalApi.setData({});
  appModalApi.open();
}

function handleEdit(record: BusinessApp) {
  appModalApi.setData({ id: record.id });
  appModalApi.open();
}

function handleMenus(record: BusinessApp) {
  menusModalApi.setData({
    id: record.id == null ? undefined : String(record.id),
    menuIds: record.menuIds ?? [],
    name: record.name,
    status: record.status,
    version: record.version,
  });
  menusModalApi.open();
}

function handlePublish(record: BusinessApp) {
  window.modal.confirm({
    title: t('pages.system.businessApp.publishTitle'),
    content: t('pages.system.businessApp.publishContent', {
      name: record.name,
    }),
    onOk: async () => {
      await businessAppPublish({ id: record.id!, version: record.version });
      await query();
    },
  });
}

function handleOffline(record: BusinessApp) {
  window.modal.confirm({
    title: t('pages.system.businessApp.offlineTitle'),
    content: t('pages.system.businessApp.offlineContent', {
      name: record.name,
    }),
    okType: 'danger',
    onOk: async () => {
      await businessAppOffline({ id: record.id!, version: record.version });
      await query();
    },
  });
}

async function handleDelete(record: BusinessApp) {
  await businessAppRemove([record.id!]);
  await query();
}

function handleMultiDelete() {
  const rows = getCheckedRows();
  window.modal.confirm({
    title: t('pages.common.tip'),
    okType: 'danger',
    content: t('pages.system.businessApp.deleteSelectedContent', {
      count: rows.length,
    }),
    onOk: async () => {
      await businessAppRemove(rows.map((row) => row.id!));
      tableRef.value?.clearCheckboxRow();
      tableRef.value?.clearCheckboxReserve();
      await query();
    },
  });
}

function getCheckedRows() {
  const table = tableRef.value;
  if (!table) {
    return [];
  }
  return [
    ...table.getCheckboxRecords(),
    ...table.getCheckboxReserveRecords(),
  ] as BusinessApp[];
}

const statusMeta: Record<string, { color: string; text: string }> = {
  draft: { color: 'default', text: 'pages.system.businessApp.draft' },
  published: { color: 'success', text: 'pages.system.businessApp.published' },
  offline: { color: 'warning', text: 'pages.system.businessApp.offline' },
};

function statusOf(status?: string) {
  const meta = statusMeta[status ?? 'draft'];
  if (!meta) {
    return { color: 'default', text: status ?? '-' };
  }
  return { color: meta.color, text: t(meta.text) };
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
      :delay="300"
      :spinning="tableLoading"
      size="large"
    >
      <div class="flex h-full flex-col gap-3">
        <BusinessAppSearch
          ref="searchFormRef"
          @reset="handleSearchReset"
          @submit="handleSearchSubmit"
        >
          <template #toolbar>
            <Space>
              <a-button
                v-access:code="['system:business-app:add']"
                :icon="h(PlusOutlined)"
                type="primary"
                @click="handleAdd"
              >
                {{ $t('pages.common.add') }}
              </a-button>
              <a-button
                v-access:code="['system:business-app:remove']"
                danger
                :disabled="!canBatchDelete"
                :icon="h(DeleteOutlined)"
                type="primary"
                @click="handleMultiDelete"
              >
                {{ $t('pages.common.delete') }}
              </a-button>
            </Space>
          </template>
        </BusinessAppSearch>
        <div class="bg-card flex-1 overflow-hidden rounded-lg">
          <VxeGrid
            ref="tableRef"
            class="pt-0 pb-2"
            v-bind="gridOptions"
            v-on="gridEvents"
          >
            <template #toolbar-left>
              <div class="text-[16px] font-medium">
                {{ $t('pages.system.businessApp.listTitle') }}
              </div>
            </template>
            <template #owner="{ row }">
              {{ ownerNames[String(row.ownerUserId)] ?? `#${row.ownerUserId}` }}
            </template>
            <template #status="{ row }">
              <Tag :color="statusOf(row.status).color">
                {{ statusOf(row.status).text }}
              </Tag>
            </template>
            <template #menus="{ row }">
              {{ row.menuIds?.length ?? 0 }}
            </template>
            <template #scopes="{ row }">
              {{ summarizeScopes(row.scopes ?? []) }}
            </template>
            <template #action="{ row }">
              <Space>
                <action-button
                  v-access:code="['system:business-app:edit']"
                  @click="handleEdit(row)"
                >
                  {{ $t('pages.common.edit') }}
                </action-button>
                <action-button
                  v-access:code="['system:business-app:edit']"
                  @click="handleMenus(row)"
                >
                  {{ $t('pages.system.businessApp.configMenus') }}
                </action-button>
                <action-button
                  v-if="row.status !== 'published'"
                  v-access:code="['system:business-app:publish']"
                  @click="handlePublish(row)"
                >
                  {{ $t('pages.system.businessApp.publish') }}
                </action-button>
                <action-button
                  v-else
                  v-access:code="['system:business-app:publish']"
                  danger
                  @click="handleOffline(row)"
                >
                  {{ $t('pages.system.businessApp.takeOffline') }}
                </action-button>
                <Tooltip
                  v-if="!canDeleteBusinessApp(row)"
                  :title="$t('pages.system.businessApp.deleteDisabledTip')"
                >
                  <span class="inline-block cursor-not-allowed">
                    <action-button
                      v-access:code="['system:business-app:remove']"
                      danger
                      disabled
                    >
                      {{ $t('pages.common.delete') }}
                    </action-button>
                  </span>
                </Tooltip>
                <Popconfirm
                  v-else
                  placement="left"
                  :title="$t('pages.system.businessApp.deleteConfirm')"
                  @confirm="handleDelete(row)"
                >
                  <action-button
                    v-access:code="['system:business-app:remove']"
                    danger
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

    <AppFormModal @reload="() => query()" />
    <MenusFormModal @reload="() => query()" />
  </Page>
</template>
