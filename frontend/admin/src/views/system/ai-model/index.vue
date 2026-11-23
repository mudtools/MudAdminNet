<script setup lang="ts">
import type { AiModel } from '@/api/system/ai-model/model';
import type { SwitchProps } from 'antdv-next';
import type { VxeGridInstance, VxeGridListeners } from 'vxe-table';

import { h, ref, useTemplateRef } from 'vue';

import {
  aiModelChangeStatus,
  aiModelList,
  aiModelRemove,
  aiModelSetDefault,
  aiModelTest,
} from '@/api/system/ai-model';
import { Page, useVbenDrawer, useVbenModal } from '@/components';
import { useAccess } from '@/components/access';
import { ApiSwitch } from '@/components/global';
import {
  resolveQueryFormValues,
  useTableQuery,
  withDefaultVxeGridOptions,
} from '@/components/vxe-table';
import { YesNo } from '@/constants';
import {
  BarChartOutlined,
  DeleteOutlined,
  PlusOutlined,
} from '@antdv-next/icons';
import { Popconfirm, Space, Spin } from 'antdv-next';
import { VxeGrid } from 'vxe-table';

import aiModelDrawer from './ai-model-drawer.vue';
import AiModelSearchForm from './ai-model-search.vue';
import aiUsageModal from './ai-usage-modal.vue';
import { columns } from './data';

const searchFormRef = ref<InstanceType<typeof AiModelSearchForm>>();
const tableLoading = ref(false);

const gridOptions = withDefaultVxeGridOptions<AiModel>({
  checkboxConfig: { highlight: true, reserve: true },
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
          return await aiModelList({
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
  rowConfig: { keyField: 'id' },
  toolbarConfig: {
    slots: { buttons: 'toolbar-left' },
  },
  id: 'system-ai-model-index',
});

const tableRef = useTemplateRef<VxeGridInstance<AiModel>>('tableRef');
const { query, reload } = useTableQuery(
  searchFormRef,
  tableRef,
  syncCheckedRows,
);
const checkedRows = ref<AiModel[]>([]);

const gridEvents: VxeGridListeners = {
  checkboxAll: syncCheckedRows,
  checkboxChange: syncCheckedRows,
};

const [AiModelDrawer, drawerApi] = useVbenDrawer({
  connectedComponent: aiModelDrawer,
});

const [AiUsageModal, usageModalApi] = useVbenModal({
  connectedComponent: aiUsageModal,
});

function handleOpenUsage() {
  usageModalApi.open();
}

function handleAdd() {
  drawerApi.setData({});
  drawerApi.open();
}

function handleEdit(record: AiModel) {
  drawerApi.setData({ id: record.id });
  drawerApi.open();
}

async function handleSetDefault(row: AiModel) {
  await aiModelSetDefault(row.id);
  await query();
}

async function handleTest(row: AiModel) {
  const result = await aiModelTest(row.id);
  if (result.success) {
    window.message.success(`连通正常（${result.latencyMs} ms）`);
  } else {
    window.modal.warning({
      title: '连通性测试失败',
      content: result.message ?? '上游未返回错误信息',
    });
  }
}

async function handleDelete(row: AiModel) {
  await aiModelRemove([row.id]);
  tableRef.value?.setCheckboxRow(row, false);
  await query();
}

function handleMultiDelete() {
  const ids = getCheckedRows().map((row) => row.id);
  window.modal.confirm({
    title: '提示',
    okType: 'danger',
    content: `确认删除选中的${ids.length}条记录吗？`,
    onOk: async () => {
      await aiModelRemove(ids);
      tableRef.value?.clearCheckboxRow();
      tableRef.value?.clearCheckboxReserve();
      await query();
    },
  });
}

const { hasAccessByCodes } = useAccess();

async function handleChangeStatus(
  checked: SwitchProps['checked'],
  row: AiModel,
) {
  await aiModelChangeStatus({
    id: row.id,
    status: checked ? '0' : '1',
  });
}

function handleSearchSubmit(data: Record<string, any>) {
  reload(data);
}

function handleSearchReset() {
  reload();
}

function getCheckedRows() {
  const table = tableRef.value;
  if (!table) {
    return [];
  }
  return [
    ...table.getCheckboxRecords(),
    ...table.getCheckboxReserveRecords(),
  ] as AiModel[];
}

function syncCheckedRows() {
  checkedRows.value = getCheckedRows();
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
      <div class="flex h-full flex-col gap-3">
        <AiModelSearchForm
          ref="searchFormRef"
          @reset="handleSearchReset"
          @submit="handleSearchSubmit"
        >
          <template #toolbar>
            <Space>
              <a-button
                v-access:code="['ai:model:add']"
                :icon="h(PlusOutlined)"
                type="primary"
                @click="handleAdd"
              >
                {{ $t('pages.common.add') }}
              </a-button>
              <a-button
                v-access:code="['ai:model:list']"
                :icon="h(BarChartOutlined)"
                @click="handleOpenUsage"
              >
                用量统计
              </a-button>
              <a-button
                v-access:code="['ai:model:remove']"
                :icon="h(DeleteOutlined)"
                danger
                :disabled="checkedRows.length === 0"
                type="primary"
                @click="handleMultiDelete"
              >
                {{ $t('pages.common.delete') }}
              </a-button>
            </Space>
          </template>
        </AiModelSearchForm>
        <div class="bg-card flex-1 overflow-hidden rounded-lg">
          <VxeGrid
            ref="tableRef"
            v-bind="gridOptions"
            v-on="gridEvents"
            class="pt-0 pb-2"
          >
            <template #toolbar-left>
              <div class="text-[16px] font-medium">AI 模型列表</div>
            </template>
            <template #status="{ row }">
              <ApiSwitch
                :api="(checked) => handleChangeStatus(checked, row)"
                checked-text="启用"
                :disabled="!hasAccessByCodes(['ai:model:edit'])"
                :value="row.status === '0'"
                un-checked-text="停用"
                @reload="() => query()"
              />
            </template>
            <template #action="{ row }">
              <Space>
                <action-button
                  v-access:code="['ai:model:edit']"
                  @click="handleEdit(row)"
                >
                  {{ $t('pages.common.edit') }}
                </action-button>
                <action-button
                  v-access:code="['ai:model:edit']"
                  :disabled="row.isDefault === YesNo.Yes"
                  @click="handleSetDefault(row)"
                >
                  设为默认
                </action-button>
                <action-button
                  v-access:code="['ai:model:edit']"
                  @click="handleTest(row)"
                >
                  测试
                </action-button>
                <Popconfirm
                  placement="left"
                  title="确认删除？"
                  @confirm="handleDelete(row)"
                >
                  <action-button
                    v-access:code="['ai:model:remove']"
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
    <AiModelDrawer @reload="() => query()" />
    <AiUsageModal />
  </Page>
</template>
