<script setup lang="ts">
import type { AiPrompt } from '@/api/ai/prompt/model';
import type { VxeGridInstance, VxeGridListeners } from 'vxe-table';

import { h, ref, useTemplateRef } from 'vue';

import { aiPromptList, aiPromptRemove } from '@/api/ai/prompt';
import { Page, useVbenModal } from '@/components';
import {
  resolveQueryFormValues,
  useTableQuery,
  withDefaultVxeGridOptions,
} from '@/components/vxe-table';
import { DeleteOutlined, PlusOutlined } from '@antdv-next/icons';
import { Popconfirm, Space, Spin } from 'antdv-next';
import { VxeGrid } from 'vxe-table';

import { columns } from './data';
import PromptModal from './prompt-modal.vue';
import PromptSearchForm from './prompt-search.vue';

const searchFormRef = ref<InstanceType<typeof PromptSearchForm>>();
const tableRef = useTemplateRef<VxeGridInstance<AiPrompt>>('tableRef');
const tableLoading = ref(false);
const checkedRows = ref<AiPrompt[]>([]);

const gridOptions = withDefaultVxeGridOptions<AiPrompt>({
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
          return await aiPromptList({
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
  toolbarConfig: { slots: { buttons: 'toolbar-left' } },
  id: 'ai-prompt-index',
});

const gridEvents: VxeGridListeners = {
  checkboxAll: syncCheckedRows,
  checkboxChange: syncCheckedRows,
};

const { query, reload } = useTableQuery(
  searchFormRef,
  tableRef,
  syncCheckedRows,
);

const [PromptModalComponent, modalApi] = useVbenModal({
  connectedComponent: PromptModal,
});

function handleAdd() {
  modalApi.setData({});
  modalApi.open();
}

function handleEdit(record: AiPrompt) {
  modalApi.setData({ id: record.id });
  modalApi.open();
}

function getCheckedRows() {
  const table = tableRef.value;
  if (!table) {
    return [];
  }
  return [
    ...table.getCheckboxRecords(),
    ...table.getCheckboxReserveRecords(),
  ] as AiPrompt[];
}

function syncCheckedRows() {
  checkedRows.value = getCheckedRows();
}

async function handleDelete(record: AiPrompt) {
  await aiPromptRemove({
    ids: [record.id],
    versions: [record.version ?? 1],
  });
  tableRef.value?.setCheckboxRow(record, false);
  await query();
}

function handleMultiDelete() {
  const records = getCheckedRows();
  if (records.length === 0) {
    return;
  }
  window.modal.confirm({
    title: '删除提示词',
    content: `确认删除选中的 ${records.length} 条提示词吗？已发布智能体的快照不受影响。`,
    okText: '删除',
    okType: 'danger',
    cancelText: '取消',
    onOk: async () => {
      await aiPromptRemove({
        ids: records.map((item) => item.id),
        versions: records.map((item) => item.version ?? 1),
      });
      tableRef.value?.clearCheckboxRow();
      tableRef.value?.clearCheckboxReserve();
      await query();
    },
  });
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
      size="large"
      :spinning="tableLoading"
    >
      <div class="flex h-full flex-col gap-3">
        <PromptSearchForm
          ref="searchFormRef"
          @reset="handleSearchReset"
          @submit="handleSearchSubmit"
        >
          <template #toolbar>
            <Space>
              <a-button
                v-access:code="['ai:prompt:add']"
                :icon="h(PlusOutlined)"
                type="primary"
                @click="handleAdd"
              >
                新增提示词
              </a-button>
              <a-button
                v-access:code="['ai:prompt:remove']"
                :icon="h(DeleteOutlined)"
                danger
                :disabled="checkedRows.length === 0"
                type="primary"
                @click="handleMultiDelete"
              >
                批量删除
              </a-button>
            </Space>
          </template>
        </PromptSearchForm>
        <div class="bg-card flex-1 overflow-hidden rounded-lg">
          <VxeGrid
            ref="tableRef"
            v-bind="gridOptions"
            v-on="gridEvents"
            class="pt-0 pb-2"
          >
            <template #toolbar-left>
              <div class="text-[16px] font-medium">提示词库</div>
            </template>
            <template #empty>
              <div class="text-muted-foreground py-10 text-sm">
                暂无提示词，请新增后被智能体发布快照引用
              </div>
            </template>
            <template #action="{ row }">
              <Space>
                <action-button
                  v-access:code="['ai:prompt:edit']"
                  @click="handleEdit(row)"
                >
                  编辑
                </action-button>
                <Popconfirm
                  placement="left"
                  title="确认删除该提示词？"
                  @confirm="handleDelete(row)"
                >
                  <action-button
                    v-access:code="['ai:prompt:remove']"
                    danger
                    @click.stop=""
                  >
                    删除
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
    <PromptModalComponent @reload="() => query()" />
  </Page>
</template>
