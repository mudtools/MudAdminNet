<script setup lang="ts">
import type { AiModel, AiModelType } from '@/api/ai/model/model';
import type { SwitchProps } from 'antdv-next';
import type { VxeGridInstance, VxeGridListeners } from 'vxe-table';

import {
  computed,
  h,
  nextTick,
  onMounted,
  reactive,
  ref,
  useTemplateRef,
  watch,
} from 'vue';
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
  AppstoreOutlined,
  BarChartOutlined,
  BarsOutlined,
  DeleteOutlined,
  LeftOutlined,
  PlusOutlined,
  RightOutlined,
} from '@antdv-next/icons';
import { YesNo } from '@mud/foundation';
import { useI18n } from '@mud/ui/locales';
import { Button, Popconfirm, Segmented, Space, Spin } from 'antdv-next';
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
/** 卡片视图（面板）：与表格视图共用同一份查询条件与选中态 */
const viewMode = ref<'card' | 'table'>('card');
const cardRows = ref<AiModel[]>([]);
const cardLoading = ref(false);
const cardPage = reactive({ pageNum: 1, pageSize: 12, total: 0 });
/** 最近一次提交的筛选条件，卡片模式翻页时复用 */
const currentValues = ref<Record<string, any>>({});
/** 总记录数（区分"从未配置"与"筛选无结果"，只有前者才展示接入引导） */
const totalCount = ref(0);
/** 本次查询是否带筛选条件 */
const filtersActive = ref(false);
/** 是否存在启用的对话模型：没有 Chat 时 AI 助手不可用，需在看板上提示 */
const hasEnabledChatModel = ref(true);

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
          applyQueryMeta(values, resp?.total ?? 0);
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
 * 视图切换：表格由 VxeGrid 重建后 autoLoad（querySuccess 回填勾选态），
 * 卡片视图需要主动按当前筛选条件拉取分页数据。
 */
watch(viewMode, async (mode) => {
  if (mode === 'card') {
    await loadCards();
  }
});

onMounted(() => {
  void loadCards();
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

async function handleSearchSubmit(data: Record<string, any>) {
  currentValues.value = data;
  clearSelection();
  if (viewMode.value === 'table') {
    await reload(data);
    return;
  }
  cardPage.pageNum = 1;
  await loadCards();
}

async function handleSearchReset() {
  currentValues.value = {};
  clearSelection();
  if (viewMode.value === 'table') {
    await reload();
    return;
  }
  cardPage.pageNum = 1;
  await loadCards();
}

/** 记录总数与筛选态：两套视图共用，空态引导据此决定是否展示 */
function applyQueryMeta(values: Record<string, any>, total: number) {
  totalCount.value = total;
  filtersActive.value = !!(values.keyword || values.status || values.modelType);
}

function buildCardQuery(
  values: Record<string, any>,
  pageNum: number,
  pageSize: number,
) {
  const keyword = String(values.keyword ?? '').trim();
  return {
    keyword: keyword || undefined,
    modelType: (values.modelType || undefined) as AiModelType | undefined,
    pageNum,
    pageSize,
    status: (values.status || undefined) as string | undefined,
  };
}

async function loadCards() {
  cardLoading.value = true;
  try {
    const [resp] = await Promise.all([
      aiModelList(
        buildCardQuery(
          currentValues.value,
          cardPage.pageNum,
          cardPage.pageSize,
        ),
      ),
      // 与表格视图一致：附带一次轻量查询判断是否缺少启用的对话模型
      aiModelList({ pageNum: 1, pageSize: 1, modelType: 'Chat', status: '0' })
        .then((page) => {
          hasEnabledChatModel.value = (page.total ?? 0) > 0;
        })
        .catch(() => {
          // 附加查询失败时不要误报"缺少对话模型"
        }),
    ]);
    cardRows.value = resp?.rows ?? [];
    cardPage.total = Number(resp?.total ?? 0);
    applyQueryMeta(currentValues.value, cardPage.total);
    // 删除末页最后一条时回退一页，避免停在空页
    if (cardRows.value.length === 0 && cardPage.pageNum > 1) {
      cardPage.pageNum -= 1;
      await loadCards();
    }
  } catch {
    window.message.error(t('pages.ai.model.listLoadFailed'));
  } finally {
    cardLoading.value = false;
  }
}

async function refresh() {
  if (viewMode.value === 'table') {
    await query();
    return;
  }
  await loadCards();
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

function previousPage() {
  if (cardPage.pageNum <= 1) {
    return;
  }
  cardPage.pageNum -= 1;
  void loadCards();
}

function nextPage() {
  if (cardPage.pageNum * cardPage.pageSize >= cardPage.total) {
    return;
  }
  cardPage.pageNum += 1;
  void loadCards();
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
              <Segmented
                v-model:value="viewMode"
                class="shrink-0"
                :options="[
                  {
                    label: $t('pages.ai.model.viewCard'),
                    value: 'card',
                    icon: h(AppstoreOutlined),
                  },
                  {
                    label: $t('pages.ai.model.viewList'),
                    value: 'table',
                    icon: h(BarsOutlined),
                  },
                ]"
              />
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

          <div v-else class="flex h-full flex-col gap-3 overflow-auto p-3">
            <div class="min-h-0 flex-1">
              <Spin :spinning="cardLoading">
                <AiModelEmpty
                  v-if="!cardLoading && cardRows.length === 0"
                  :filters-active="filtersActive"
                  :total-count="totalCount"
                  @preset="handleAddWithPreset"
                />
                <div
                  v-else-if="cardRows.length > 0"
                  class="grid grid-cols-1 gap-3 sm:grid-cols-2 lg:grid-cols-3 2xl:grid-cols-4"
                >
                  <AiModelCard
                    v-for="record in cardRows"
                    :key="record.id"
                    :can-edit="canEditModel"
                    :can-remove="canRemoveModel"
                    :checked="isSelected(record)"
                    :record="record"
                    :status-api="
                      (checked) => handleChangeStatus(checked, record)
                    "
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
                </div>
              </Spin>
            </div>

            <div v-if="cardRows.length > 0" class="flex shrink-0 justify-end">
              <Space>
                <Button
                  :disabled="cardPage.pageNum <= 1"
                  :icon="h(LeftOutlined)"
                  @click="previousPage"
                >
                  {{ $t('pages.ai.model.previousPage') }}
                </Button>
                <span class="text-sm">
                  {{ cardPage.pageNum }} /
                  {{
                    Math.max(1, Math.ceil(cardPage.total / cardPage.pageSize))
                  }}
                </span>
                <Button
                  :disabled="
                    cardPage.pageNum * cardPage.pageSize >= cardPage.total
                  "
                  :icon="h(RightOutlined)"
                  @click="nextPage"
                >
                  {{ $t('pages.ai.model.nextPage') }}
                </Button>
              </Space>
            </div>
          </div>
        </div>
      </div>
    </Spin>
    <AiModelDrawer @reload="() => refresh()" />
  </Page>
</template>
