<script setup lang="ts">
import type { AiModel } from '@/api/system/ai-model/model';
import type { SearchField } from '@/components/table';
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
import { SearchForm } from '@/components/table';
import {
  resolveQueryFormValues,
  useTableQuery,
  withDefaultVxeGridOptions,
} from '@/components/vxe-table';
import {
  BarChartOutlined,
  DeleteOutlined,
  PlusOutlined,
} from '@antdv-next/icons';
import { DictEnum, YesNo } from '@mud/foundation';
import { Popconfirm, Space, Spin } from 'antdv-next';
import { VxeGrid } from 'vxe-table';

import aiModelDrawer from './ai-model-drawer.vue';
import aiUsageModal from './ai-usage-modal.vue';
import { columns } from './data';
import { showTestResult } from './test-result';

const searchFormRef = ref<InstanceType<typeof SearchForm>>();
const searchFields: SearchField[] = [
  {
    label: '状态',
    name: 'status',
    type: 'select',
    dict: DictEnum.SYS_NORMAL_DISABLE,
  },
];
const tableLoading = ref(false);
/** 总记录数（区分"从未配置"与"筛选无结果"，只有前者才展示接入引导） */
const totalCount = ref(0);
/** 本次查询是否带筛选条件 */
const filtersActive = ref(false);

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
          const resp = await aiModelList({
            pageNum: page.currentPage,
            pageSize: page.pageSize,
            ...values,
          });
          totalCount.value = resp?.total ?? 0;
          filtersActive.value = !!(values.keyword || values.status);
          return resp;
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

/** 空态引导：带上 presetKey 打开抽屉，由抽屉自动套用模板（用户只需补密钥） */
function handleAddWithPreset(presetKey: string) {
  drawerApi.setData({ presetKey });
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
  // 只带 id：测试已落库配置（保存前测草稿走抽屉里的「测试连接」）
  const result = await aiModelTest({
    id: row.id,
    timeoutSeconds: row.timeoutSeconds,
  });
  showTestResult(result);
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
        <SearchForm
          ref="searchFormRef"
          :fields="searchFields"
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
        </SearchForm>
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
            <template #empty>
              <div
                v-if="totalCount === 0 && !filtersActive"
                class="flex flex-col items-center gap-2 py-10"
              >
                <div class="text-[15px] font-medium">还没有可用模型</div>
                <div
                  class="text-muted-foreground max-w-[520px] text-center text-sm leading-6"
                >
                  AI 助手依赖至少一个启用的模型。推荐先接入 DeepSeek（一个 API
                  Key 即可）：套用模板后只需填写密钥，保存前还能先测通。
                </div>
                <a-button
                  v-access:code="['ai:model:add']"
                  class="mt-2"
                  type="primary"
                  @click="handleAddWithPreset('deepseek')"
                >
                  接入 DeepSeek
                </a-button>
              </div>
              <div v-else class="text-muted-foreground py-10 text-sm">
                无匹配记录，请调整筛选条件
              </div>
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
