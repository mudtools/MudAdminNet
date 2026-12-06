<script setup lang="ts">
import type { AiModel, AiModelType } from '@/api/ai/model/model';
import type { SwitchProps } from 'antdv-next';
import type { VxeGridInstance, VxeGridListeners } from 'vxe-table';

import { h, ref, useTemplateRef } from 'vue';
import { useRouter } from 'vue-router';

import {
  aiModelChangeStatus,
  aiModelList,
  aiModelRemove,
  aiModelSetDefault,
  aiModelTest,
} from '@/api/ai/model';
import { Page, useVbenDrawer } from '@/components';
import { useAccess } from '@/components/access';
import { ApiSwitch } from '@/components/global';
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
import { YesNo } from '@mud/foundation';
import { useI18n } from '@mud/ui/locales';
import { Popconfirm, Space, Spin } from 'antdv-next';
import { VxeGrid } from 'vxe-table';

import aiModelDrawer from './ai-model-drawer.vue';
import AiModelSearchForm from './ai-model-search.vue';
import { columns } from './data';
import { showTestResult } from './test-result';

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, number | string>) => string;
};

const router = useRouter();
const searchFormRef = ref<InstanceType<typeof AiModelSearchForm>>();
const tableLoading = ref(false);
/** 总记录数（区分"从未配置"与"筛选无结果"，只有前者才展示接入引导） */
const totalCount = ref(0);
/** 本次查询是否带筛选条件 */
const filtersActive = ref(false);
/** 是否存在启用的对话模型：没有 Chat 时 AI 助手不可用，需在看板上提示 */
const hasEnabledChatModel = ref(true);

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
          const [resp, chatPage] = await Promise.all([
            aiModelList({
              pageNum: page.currentPage,
              pageSize: page.pageSize,
              ...values,
            }),
            // 附带一次轻量查询：只关心"是否存在启用的 Chat 模型"
            aiModelList({
              pageNum: 1,
              pageSize: 1,
              modelType: 'Chat',
              status: '0',
            }).catch(() => null),
          ]);
          totalCount.value = resp?.total ?? 0;
          // 附加查询失败时不要误报"缺少对话模型"
          if (chatPage) {
            hasEnabledChatModel.value = (chatPage.total ?? 0) > 0;
          }
          filtersActive.value = !!(
            values.keyword ||
            values.status ||
            values.modelType
          );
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

/** 用量看板是独立页面（权限码 ai:usage:list），模型页只做跳转 */
function handleOpenUsage() {
  router.push('/ai/usage');
}

function handleAdd() {
  drawerApi.setData({});
  drawerApi.open();
}

/** 空态引导：带上用途与 presetKey 打开抽屉，由抽屉自动套用该用途模板（用户只需补密钥） */
function handleAddWithPreset(presetKey: string, presetType: AiModelType) {
  drawerApi.setData({ presetKey, presetType });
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
  const rows = getCheckedRows();
  if (rows.some((row) => row.isDefault === YesNo.Yes)) {
    window.message.warning(t('pages.ai.model.multiDeleteDefaultBlocked'));
    return;
  }
  const ids = rows.map((row) => row.id);
  window.modal.confirm({
    title: t('pages.common.tip'),
    okType: 'danger',
    content: t('pages.common.deleteSelected', { count: ids.length }),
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
  // 停用前提示影响：引用该模型的智能体与降级链会不可用
  if (!checked) {
    const proceed = await new Promise<boolean>((resolve) => {
      window.modal.confirm({
        zIndex: 3000,
        title: t('pages.ai.model.disableConfirmTitle'),
        content: t('pages.ai.model.disableConfirmContent'),
        onOk: () => resolve(true),
        onCancel: () => resolve(false),
      });
    });
    if (!proceed) {
      await query();
      return;
    }
  }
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
                v-access:code="['ai:usage:list']"
                :icon="h(BarChartOutlined)"
                @click="handleOpenUsage"
              >
                {{ $t('pages.ai.model.usageAnalysis') }}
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
        <div
          v-if="totalCount > 0 && !hasEnabledChatModel"
          class="border-warning/30 bg-warning/10 text-warning flex flex-wrap items-center justify-between gap-2 rounded-lg border px-4 py-2 text-sm"
        >
          <span>{{ $t('pages.ai.model.missingChatModel') }}</span>
          <a-button
            v-access:code="['ai:model:add']"
            size="small"
            type="primary"
            @click="handleAddWithPreset('deepseek', 'Chat')"
          >
            {{ $t('pages.ai.model.addChatModel') }}
          </a-button>
        </div>
        <div class="bg-card flex-1 overflow-hidden rounded-lg">
          <VxeGrid
            ref="tableRef"
            v-bind="gridOptions"
            v-on="gridEvents"
            class="pt-0 pb-2"
          >
            <template #toolbar-left>
              <div class="text-[16px] font-medium">
                {{ $t('pages.ai.model.listTitle') }}
              </div>
            </template>
            <template #empty>
              <div
                v-if="totalCount === 0 && !filtersActive"
                class="flex flex-col items-center gap-2 py-10"
              >
                <div class="text-[15px] font-medium">
                  {{ $t('pages.ai.model.emptyTitle') }}
                </div>
                <div
                  class="text-muted-foreground max-w-[520px] text-center text-sm leading-6"
                >
                  {{ $t('pages.ai.model.emptyDescription') }}
                </div>
                <div
                  class="mt-2 flex flex-wrap items-center justify-center gap-2"
                >
                  <a-button
                    v-access:code="['ai:model:add']"
                    type="primary"
                    @click="handleAddWithPreset('deepseek', 'Chat')"
                  >
                    {{ $t('pages.ai.model.connectChatModel') }}
                  </a-button>
                  <a-button
                    v-access:code="['ai:model:add']"
                    @click="handleAddWithPreset('qwen', 'Embedding')"
                  >
                    {{ $t('pages.ai.model.connectEmbeddingModel') }}
                  </a-button>
                  <a-button
                    v-access:code="['ai:model:add']"
                    @click="handleAddWithPreset('siliconflow', 'Rerank')"
                  >
                    {{ $t('pages.ai.model.connectRerankModel') }}
                  </a-button>
                </div>
                <div
                  class="text-muted-foreground max-w-[560px] text-center text-xs"
                >
                  {{ $t('pages.ai.model.emptyKnowledgeHint') }}
                </div>
              </div>
              <div v-else class="text-muted-foreground py-10 text-sm">
                {{ $t('pages.ai.model.noMatch') }}
              </div>
            </template>
            <template #status="{ row }">
              <ApiSwitch
                :api="(checked) => handleChangeStatus(checked, row)"
                :checked-text="$t('pages.common.enable')"
                :disabled="
                  !hasAccessByCodes(['ai:model:edit']) ||
                  row.isDefault === YesNo.Yes
                "
                :value="row.status === '0'"
                :un-checked-text="$t('pages.common.disable')"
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
                  {{ $t('pages.ai.model.setDefault') }}
                </action-button>
                <action-button
                  v-access:code="['ai:model:edit']"
                  @click="handleTest(row)"
                >
                  {{ $t('pages.ai.model.test') }}
                </action-button>
                <Popconfirm
                  placement="left"
                  :title="$t('pages.common.deleteConfirm')"
                  @confirm="handleDelete(row)"
                >
                  <action-button
                    v-access:code="['ai:model:remove']"
                    danger
                    :disabled="row.isDefault === YesNo.Yes"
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
  </Page>
</template>
