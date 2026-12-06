<script setup lang="ts">
import type {
  AiMcpServer,
  AiMcpServerDeletePayload,
} from '@/api/ai/mcp-server/model';
import type { SwitchProps } from 'antdv-next';
import type { VxeGridInstance, VxeGridListeners } from 'vxe-table';

import { h, ref, useTemplateRef } from 'vue';

import {
  aiMcpServerList,
  aiMcpServerProbe,
  aiMcpServerRemove,
  aiMcpServerUpdate,
} from '@/api/ai/mcp-server';
import { Page, useVbenDrawer } from '@/components';
import { useAccess } from '@/components/access';
import { ApiSwitch } from '@/components/global';
import {
  resolveQueryFormValues,
  useTableQuery,
  withDefaultVxeGridOptions,
} from '@/components/vxe-table';
import { DeleteOutlined, PlusOutlined } from '@antdv-next/icons';
import { useI18n } from '@mud/ui/locales';
import { Popconfirm, Space, Spin, Tag } from 'antdv-next';
import { VxeGrid } from 'vxe-table';

import aiMcpServerDrawer from './ai-mcp-server-drawer.vue';
import AiMcpServerSearchForm from './ai-mcp-server-search.vue';
import { columns } from './data';
import {
  buildAiMcpServerDeletePayload,
  buildAiMcpServerStatusPayload,
  translateAiMcpError,
} from './model';
import { showMcpProbeResult } from './test-result';

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

const searchFormRef = ref<InstanceType<typeof AiMcpServerSearchForm>>();
const tableRef = useTemplateRef<VxeGridInstance<AiMcpServer>>('tableRef');
const tableLoading = ref(false);
const totalCount = ref(0);
const filtersActive = ref(false);
const checkedRows = ref<AiMcpServer[]>([]);
const probingId = ref<string>();

const gridOptions = withDefaultVxeGridOptions<AiMcpServer>({
  checkboxConfig: { highlight: true, reserve: true },
  columns,
  height: 'auto',
  id: 'system-ai-mcp-server-index',
  keepSource: true,
  pagerConfig: {},
  proxyConfig: {
    showLoading: false,
    ajax: {
      query: async ({ page }, formValues) => {
        const values = await resolveQueryFormValues(searchFormRef, formValues);
        tableLoading.value = true;
        try {
          const resp = await aiMcpServerList({
            pageNum: page.currentPage,
            pageSize: page.pageSize,
            ...values,
          });
          totalCount.value = resp?.total ?? 0;
          filtersActive.value = !!(values.name || values.status);
          return resp;
        } finally {
          tableLoading.value = false;
        }
      },
    },
  },
  rowConfig: { keyField: 'id' },
  toolbarConfig: { slots: { buttons: 'toolbar-left' } },
});

const { query, reload } = useTableQuery(
  searchFormRef,
  tableRef,
  syncCheckedRows,
);

const gridEvents: VxeGridListeners = {
  checkboxAll: syncCheckedRows,
  checkboxChange: syncCheckedRows,
};

const [AiMcpServerDrawer, drawerApi] = useVbenDrawer({
  connectedComponent: aiMcpServerDrawer,
});

const { hasAccessByCodes } = useAccess();

function handleAdd() {
  drawerApi.setData({});
  drawerApi.open();
}

function handleEdit(row: AiMcpServer) {
  drawerApi.setData({ id: row.id });
  drawerApi.open();
}

async function handleChangeStatus(
  checked: SwitchProps['checked'],
  row: AiMcpServer,
) {
  try {
    await aiMcpServerUpdate(
      buildAiMcpServerStatusPayload(row, checked ? '0' : '1'),
    );
  } catch (error) {
    window.message.error(
      translateAiMcpError(error, t) ||
        t('pages.ai.mcpServer.statusUpdateFailed'),
    );
  }
}

async function runProbe(row: AiMcpServer) {
  probingId.value = row.id;
  try {
    // 探针没有服务 ID，也无法读取已保存的请求头明文。
    const result = await aiMcpServerProbe({
      endpoint: row.endpoint,
      headers: null,
    });
    showMcpProbeResult(result, t);
  } catch (error) {
    window.message.error(
      translateAiMcpError(error, t) ||
        t('pages.ai.mcpServer.probeRequestFailed'),
    );
  } finally {
    probingId.value = undefined;
  }
}

function handleTest(row: AiMcpServer) {
  if (row.headerNames.length > 0) {
    window.modal.confirm({
      title: t('pages.ai.mcpServer.listTestTitle'),
      content: t('pages.ai.mcpServer.listTestContent'),
      okType: 'primary',
      onOk: () => runProbe(row),
    });
    return;
  }
  void runProbe(row);
}

async function handleDelete(row: AiMcpServer) {
  let payload: AiMcpServerDeletePayload;
  try {
    payload = buildAiMcpServerDeletePayload([row]);
  } catch (error) {
    window.message.error(
      translateAiMcpError(error, t) || t('pages.ai.mcpServer.dataIncomplete'),
    );
    return;
  }
  await aiMcpServerRemove(payload);
  tableRef.value?.setCheckboxRow(row, false);
  syncCheckedRows();
  await query();
}

function handleMultiDelete() {
  let payload: AiMcpServerDeletePayload;
  try {
    payload = buildAiMcpServerDeletePayload(getCheckedRows());
  } catch (error) {
    window.message.error(
      translateAiMcpError(error, t) || t('pages.ai.mcpServer.dataIncomplete'),
    );
    return;
  }
  window.modal.confirm({
    title: t('pages.common.deleteConfirm'),
    okType: 'danger',
    content: t('pages.ai.mcpServer.deleteSelectedConfirm', {
      count: payload.ids.length,
    }),
    onOk: async () => {
      await aiMcpServerRemove(payload);
      tableRef.value?.clearCheckboxRow();
      tableRef.value?.clearCheckboxReserve();
      syncCheckedRows();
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

function getCheckedRows() {
  const table = tableRef.value;
  if (!table) {
    return [];
  }
  return [
    ...table.getCheckboxRecords(),
    ...table.getCheckboxReserveRecords(),
  ] as AiMcpServer[];
}

function syncCheckedRows() {
  checkedRows.value = getCheckedRows();
}
</script>

<template>
  <Page :auto-content-height="true">
    <Spin
      :delay="300"
      size="large"
      :spinning="tableLoading"
      :styles="{ root: { height: '100%' }, container: { height: '100%' } }"
    >
      <div class="flex h-full flex-col gap-3">
        <AiMcpServerSearchForm
          ref="searchFormRef"
          @reset="handleSearchReset"
          @submit="handleSearchSubmit"
        >
          <template #toolbar>
            <Space>
              <a-button
                v-access:code="['ai:mcp:add']"
                :icon="h(PlusOutlined)"
                type="primary"
                @click="handleAdd"
              >
                {{ $t('pages.common.add') }}
              </a-button>
              <a-button
                v-access:code="['ai:mcp:remove']"
                :disabled="checkedRows.length === 0"
                :icon="h(DeleteOutlined)"
                danger
                type="primary"
                @click="handleMultiDelete"
              >
                {{ $t('pages.common.delete') }}
              </a-button>
            </Space>
          </template>
        </AiMcpServerSearchForm>
        <div class="bg-card flex-1 overflow-hidden rounded-lg">
          <VxeGrid
            ref="tableRef"
            v-bind="gridOptions"
            v-on="gridEvents"
            class="pt-0 pb-2"
          >
            <template #toolbar-left>
              <div class="text-[16px] font-medium">
                {{ $t('pages.ai.mcpServer.listTitle') }}
              </div>
            </template>
            <template #empty>
              <div
                v-if="totalCount === 0 && !filtersActive"
                class="flex flex-col items-center gap-2 py-10"
              >
                <div class="text-[15px] font-medium">
                  {{ $t('pages.ai.mcpServer.emptyTitle') }}
                </div>
                <div
                  class="text-muted-foreground max-w-[520px] text-center text-sm leading-6"
                >
                  {{ $t('pages.ai.mcpServer.emptyDescription') }}
                </div>
                <a-button
                  v-access:code="['ai:mcp:add']"
                  class="mt-2"
                  :icon="h(PlusOutlined)"
                  type="primary"
                  @click="handleAdd"
                >
                  {{ $t('pages.ai.mcpServer.emptyAction') }}
                </a-button>
              </div>
              <div v-else class="text-muted-foreground py-10 text-sm">
                {{ $t('pages.ai.mcpServer.noMatch') }}
              </div>
            </template>
            <template #headerNames="{ row }">
              <span
                v-if="!row.headerNames || row.headerNames.length === 0"
                class="text-muted-foreground"
              >
                {{ $t('pages.ai.mcpServer.none') }}
              </span>
              <Space v-else :size="4" wrap>
                <Tag v-for="name in row.headerNames.slice(0, 3)" :key="name">
                  {{ name }}
                </Tag>
                <Tag v-if="row.headerNames.length > 3">
                  +{{ row.headerNames.length - 3 }}
                </Tag>
              </Space>
            </template>
            <template #status="{ row }">
              <ApiSwitch
                :api="(checked) => handleChangeStatus(checked, row)"
                :checked-text="$t('pages.ai.mcpServer.enabled')"
                :disabled="!hasAccessByCodes(['ai:mcp:edit'])"
                :value="row.status === '0'"
                :un-checked-text="$t('pages.ai.mcpServer.disabled')"
                @reload="() => query()"
              />
            </template>
            <template #action="{ row }">
              <Space>
                <action-button
                  v-access:code="['ai:mcp:edit']"
                  @click="handleEdit(row)"
                >
                  {{ $t('pages.common.edit') }}
                </action-button>
                <action-button
                  v-access:code="['ai:mcp:probe']"
                  :loading="probingId === row.id"
                  @click="handleTest(row)"
                >
                  {{ $t('pages.ai.mcpServer.testConnection') }}
                </action-button>
                <Popconfirm
                  placement="left"
                  :title="$t('pages.common.deleteConfirm')"
                  @confirm="handleDelete(row)"
                >
                  <action-button
                    v-access:code="['ai:mcp:remove']"
                    danger
                    @click.stop=""
                  >
                    {{ $t('pages.common.delete') }}
                  </action-button>
                </Popconfirm>
              </Space>
            </template>
            <template #loading>
              <Spin size="large" :spinning="true" />
            </template>
          </VxeGrid>
        </div>
      </div>
    </Spin>
    <AiMcpServerDrawer @reload="() => query()" />
  </Page>
</template>
