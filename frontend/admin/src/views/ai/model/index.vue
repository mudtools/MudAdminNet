<script setup lang="ts">
import type { AiModel, AiModelType } from '@/api/ai/model/model';
import type { SwitchProps } from 'antdv-next';
import type { VxeGridInstance, VxeGridListeners } from 'vxe-table';

import { computed, h, nextTick, ref, useTemplateRef } from 'vue';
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
import { CardViewPanel } from '@mud/ui/business/card-view-panel';
import { ViewModeSwitch } from '@mud/ui/business/view-mode-switch';
import { useDualViewList } from '@mud/ui/grid/use-dual-view-list';
import { useI18n } from '@mud/ui/locales';
import { Button, Popconfirm, Space, Spin } from 'antdv-next';
import { VxeGrid } from 'vxe-table';

import AiModelCard from './ai-model-card.vue';
import aiModelDrawer from './ai-model-drawer.vue';
import AiModelEmpty from './ai-model-empty.vue';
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
/**
 * 是否存在启用的对话模型：没有 Chat 时 AI 助手不可用，需在看板上提示。
 * 初值 null 表示尚未查到（未知），只在确实为 false 时才弹提示，避免查询失败被当成缺失
 */
const hasEnabledChatModel = ref<boolean | null>(null);

const { hasAccessByCodes } = useAccess();
const canEditModel = hasAccessByCodes(['ai:model:edit']);
const canRemoveModel = hasAccessByCodes(['ai:model:remove']);

/** 卡片与表格共用选中态：切换视图不清空已勾选模型 */
const selectedMap = ref<Map<string, AiModel>>(new Map());
const selectedRows = computed(() => [...selectedMap.value.values()]);
const hasSelection = computed(() => selectedMap.value.size > 0);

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
          // 附加查询失败时不要误报"缺少对话模型"
          if (chatPage) {
            hasEnabledChatModel.value = (chatPage.total ?? 0) > 0;
          }
          totalCount.value = resp?.total ?? 0;
          return resp;
        } finally {
          tableLoading.value = false;
        }
      },
      querySuccess: () => {
        nextTick(syncCheckboxFromSelection);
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
  () => void nextTick(syncCheckboxFromSelection),
);

const gridEvents: VxeGridListeners = {
  checkboxAll: (params: { records?: AiModel[] }) => {
    const pageRows = (tableRef.value?.getData() ?? []) as AiModel[];
    const checked = new Set(
      (params.records ?? []).map((row) => String(row.id)),
    );
    for (const row of pageRows) {
      setSelected(row, checked.has(String(row.id)));
    }
  },
  checkboxChange: (params: { checked?: boolean; row?: AiModel }) => {
    if (params.row) {
      setSelected(params.row, Boolean(params.checked));
    }
  },
};

const [AiModelDrawer, drawerApi] = useVbenDrawer({
  connectedComponent: aiModelDrawer,
});

/**
 * 卡片与表格共用同一份查询条件：表格走 vxe 代理查询，卡片走分页请求。
 * 卡片取数附带一次轻量查询判断是否缺少启用的对话模型，与表格视图保持一致。
 */
const {
  viewMode,
  cardRows,
  cardLoading,
  cardPage,
  totalPages,
  currentValues,
  refresh,
  handleSearchSubmit,
  handleSearchReset,
  previousPage,
  nextPage,
} = useDualViewList<AiModel>({
  // 记住上次选择的视图模式（卡片 / 表格）
  persistKey: 'ai-model',
  buildQuery: (values, page) => {
    const keyword = String(values.keyword ?? '').trim();
    return {
      keyword: keyword || undefined,
      modelType: (values.modelType || undefined) as AiModelType | undefined,
      pageNum: page.pageNum,
      pageSize: page.pageSize,
      status: (values.status || undefined) as string | undefined,
    };
  },
  fetch: async (params) => {
    const [resp] = await Promise.all([
      aiModelList(params),
      aiModelList({ pageNum: 1, pageSize: 1, modelType: 'Chat', status: '0' })
        .then((page) => {
          hasEnabledChatModel.value = (page.total ?? 0) > 0;
        })
        .catch(() => {
          // 附加查询失败时不要误报"缺少对话模型"
        }),
    ]);
    return resp;
  },
  onError: () => window.message.error(t('pages.ai.model.listLoadFailed')),
  onLoaded: ({ total }) => {
    totalCount.value = total;
  },
  // 换筛选条件后已勾选行的语境失效，与表格视图保持一致
  onSearch: () => clearSelection(),
  table: {
    refresh: () => query(),
    search: (values) => reload(values),
  },
});

/** 本次查询是否带筛选条件：空态引导据此区分"从未配置"与"筛选无结果" */
const filtersActive = computed(() => {
  const values = currentValues.value;
  return Boolean(values.keyword || values.status || values.modelType);
});

/** 用量看板是独立页面（权限码 ai:usage:list），模型页只做跳转 */ function handleOpenUsage() {
  router.push('/ai-ops/usage');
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
  await refresh();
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
  setSelected(row, false);
  await refresh();
}

function handleMultiDelete() {
  const rows = selectedRows.value;
  if (rows.length === 0) {
    return;
  }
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
      clearSelection();
      await refresh();
    },
  });
}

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
      await refresh();
      return;
    }
  }
  await aiModelChangeStatus({
    id: row.id,
    status: checked ? '0' : '1',
  });
}

function setSelected(record: AiModel, checked: boolean) {
  const key = String(record.id);
  const next = new Map(selectedMap.value);
  if (checked) {
    next.set(key, record);
  } else {
    next.delete(key);
  }
  selectedMap.value = next;
}

function isSelected(record: AiModel) {
  return selectedMap.value.has(String(record.id));
}

function clearSelection() {
  selectedMap.value = new Map();
  tableRef.value?.clearCheckboxRow();
  tableRef.value?.clearCheckboxReserve();
}

/** 切回表格/翻页后，按共享选中态回填勾选框（含跨页保留行） */
function syncCheckboxFromSelection() {
  const table = tableRef.value;
  if (!table) {
    return;
  }
  for (const row of (table.getData() ?? []) as AiModel[]) {
    table.setCheckboxRow(row, isSelected(row));
  }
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
            <div class="flex min-w-0 flex-wrap items-center gap-2">
              <ViewModeSwitch v-model="viewMode" />
              <span class="bg-border mx-1 h-5 w-px shrink-0" />
              <Button
                v-access:code="['ai:model:add']"
                :icon="h(PlusOutlined)"
                type="primary"
                @click="handleAdd"
              >
                {{ $t('pages.common.add') }}
              </Button>
              <Button
                v-access:code="['ai:usage:list']"
                :icon="h(BarChartOutlined)"
                @click="handleOpenUsage"
              >
                {{ $t('pages.ai.model.usageAnalysis') }}
              </Button>
              <Button
                v-access:code="['ai:model:remove']"
                :icon="h(DeleteOutlined)"
                danger
                :disabled="!hasSelection"
                type="primary"
                @click="handleMultiDelete"
              >
                {{ $t('pages.common.delete') }}
              </Button>
              <span class="text-muted-foreground shrink-0 text-xs">
                {{
                  $t('pages.ai.model.selectedCount', {
                    count: selectedRows.length,
                  })
                }}
              </span>
            </div>
          </template>
        </AiModelSearchForm>
        <div
          v-if="totalCount > 0 && hasEnabledChatModel === false"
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
        <div class="bg-card min-h-0 flex-1 overflow-hidden rounded-lg">
          <VxeGrid
            v-if="viewMode === 'table'"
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
              <AiModelEmpty
                :filters-active="filtersActive"
                :total-count="totalCount"
                @preset="handleAddWithPreset"
              />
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

          <CardViewPanel
            v-else
            :loading="cardLoading"
            :page-num="cardPage.pageNum"
            :rows="cardRows"
            :total-pages="totalPages"
            @next="nextPage"
            @prev="previousPage"
          >
            <template #empty>
              <AiModelEmpty
                :filters-active="filtersActive"
                :total-count="totalCount"
                @preset="handleAddWithPreset"
              />
            </template>
            <template #default="{ record }">
              <AiModelCard
                :can-edit="canEditModel"
                :can-remove="canRemoveModel"
                :checked="isSelected(record)"
                :record="record"
                :status-api="(checked) => handleChangeStatus(checked, record)"
                :status-disabled="
                  !canEditModel || record.isDefault === YesNo.Yes
                "
                @edit="handleEdit"
                @reload="() => refresh()"
                @remove="handleDelete"
                @select="(checked) => setSelected(record, checked)"
                @set-default="handleSetDefault"
                @test="handleTest"
              />
            </template>
          </CardViewPanel>
        </div>
      </div>
    </Spin>
    <AiModelDrawer @reload="() => refresh()" />
  </Page>
</template>
