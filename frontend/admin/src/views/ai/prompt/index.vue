<script setup lang="ts">
import type { AiPrompt } from '@/api/ai/prompt/model';
import type { VxeGridInstance, VxeGridListeners } from 'vxe-table';

import { h, onMounted, reactive, ref, useTemplateRef, watch } from 'vue';

import { aiPromptList, aiPromptRemove } from '@/api/ai/prompt';
import { Page, useVbenDrawer, useVbenModal } from '@/components';
import {
  resolveQueryFormValues,
  useTableQuery,
  withDefaultVxeGridOptions,
} from '@/components/vxe-table';
import {
  AppstoreOutlined,
  BarsOutlined,
  DeleteOutlined,
  DownOutlined,
  LeftOutlined,
  PlusOutlined,
  RightOutlined,
} from '@antdv-next/icons';
import { useI18n } from '@mud/ui/locales';
import {
  Button,
  Dropdown,
  Popconfirm,
  Segmented,
  Space,
  Spin,
} from 'antdv-next';
import { VxeGrid } from 'vxe-table';

import AiPromptCard from './ai-prompt-card.vue';
import { columns } from './data';
import PromptDetailDrawer from './prompt-detail-drawer.vue';
import PromptModal from './prompt-modal.vue';
import PromptSearchForm from './prompt-search.vue';
import { promptTemplates } from './prompt-templates';

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

const searchFormRef = ref<InstanceType<typeof PromptSearchForm>>();
const tableRef = useTemplateRef<VxeGridInstance<AiPrompt>>('tableRef');
const tableLoading = ref(false);
const checkedRows = ref<AiPrompt[]>([]);
/** 卡片视图（面板）：与表格视图共用同一份筛选条件 */
const viewMode = ref<'card' | 'table'>('card');
const cardRows = ref<AiPrompt[]>([]);
const cardLoading = ref(false);
const cardPage = reactive({ pageNum: 1, pageSize: 12, total: 0 });
/** 最近一次提交的筛选条件，卡片模式翻页时复用 */
const currentValues = ref<Record<string, any>>({});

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

const [PromptDetailComponent, detailApi] = useVbenDrawer({
  connectedComponent: PromptDetailDrawer,
});

/** 视图切换：表格由 VxeGrid 重建后 autoLoad，卡片视图需主动按当前筛选拉取 */
watch(viewMode, async (mode) => {
  if (mode === 'card') {
    // 表格被销毁后选中态失效，清空避免批量删除按钮持有过期行
    checkedRows.value = [];
    await loadCards();
  }
});

onMounted(() => {
  void loadCards();
});

function handleAdd() {
  modalApi.setData({});
  modalApi.open();
}

function handleAddFromTemplate(templateId: string) {
  modalApi.setData({ templateId });
  modalApi.open();
}

function handleEdit(record: AiPrompt) {
  modalApi.setData({ id: record.id });
  modalApi.open();
}

function handleDetail(record: AiPrompt) {
  detailApi.setData({ id: record.id });
  detailApi.open();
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
  await refresh();
}

function handleMultiDelete() {
  const records = getCheckedRows();
  if (records.length === 0) {
    return;
  }
  window.modal.confirm({
    title: t('pages.ai.prompt.deleteTitle'),
    content: t('pages.ai.prompt.deleteSelectedConfirm', {
      count: records.length,
    }),
    okText: t('pages.common.delete'),
    okType: 'danger',
    cancelText: t('pages.common.cancel'),
    onOk: async () => {
      await aiPromptRemove({
        ids: records.map((item) => item.id),
        versions: records.map((item) => item.version ?? 1),
      });
      tableRef.value?.clearCheckboxRow();
      tableRef.value?.clearCheckboxReserve();
      await refresh();
    },
  });
}

async function handleSearchSubmit(data: Record<string, any>) {
  currentValues.value = data;
  if (viewMode.value === 'table') {
    await reload(data);
    return;
  }
  cardPage.pageNum = 1;
  await loadCards();
}

async function handleSearchReset() {
  currentValues.value = {};
  if (viewMode.value === 'table') {
    await reload();
    return;
  }
  cardPage.pageNum = 1;
  await loadCards();
}

/** 卡片查询只回传后端支持的筛选字段，空值不下发，避免生成空串条件 */
function buildCardQuery(
  values: Record<string, any>,
  pageNum: number,
  pageSize: number,
) {
  const keyword = String(values.keyword ?? '').trim();
  const promptKey = String(values.promptKey ?? '').trim();
  const name = String(values.name ?? '').trim();
  return {
    keyword: keyword || undefined,
    name: name || undefined,
    pageNum,
    pageSize,
    promptKey: promptKey || undefined,
  };
}

async function loadCards() {
  cardLoading.value = true;
  try {
    const resp = await aiPromptList(
      buildCardQuery(currentValues.value, cardPage.pageNum, cardPage.pageSize),
    );
    cardRows.value = resp?.rows ?? [];
    cardPage.total = Number(resp?.total ?? 0);
    // 删除末页最后一条时回退一页，避免停在空页
    if (cardRows.value.length === 0 && cardPage.pageNum > 1) {
      cardPage.pageNum -= 1;
      await loadCards();
    }
  } catch {
    window.message.error(t('pages.ai.prompt.listLoadFailed'));
  } finally {
    cardLoading.value = false;
  }
}

/** 列表刷新入口：表格走代理查询，卡片走分页加载 */
async function refresh() {
  if (viewMode.value === 'table') {
    await query();
    return;
  }
  await loadCards();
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

/** 模板菜单：暂缓模板置灰并标注原因，避免选了才发现不可用 */
const templateMenuItems = promptTemplates.map((item) => ({
  disabled: item.pending,
  key: item.id,
  label: item.pending
    ? `${t(item.nameKey)} · ${t('pages.ai.prompt.templatePending')}`
    : t(item.nameKey),
}));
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
            <div class="flex min-w-0 flex-wrap items-center gap-2">
              <Segmented
                v-model:value="viewMode"
                class="shrink-0"
                :options="[
                  {
                    label: $t('pages.ai.prompt.viewCard'),
                    value: 'card',
                    icon: h(AppstoreOutlined),
                  },
                  {
                    label: $t('pages.ai.prompt.viewList'),
                    value: 'table',
                    icon: h(BarsOutlined),
                  },
                ]"
              />
              <span class="bg-border mx-1 h-5 w-px shrink-0" />
              <Button
                v-access:code="['ai:prompt:add']"
                :icon="h(PlusOutlined)"
                type="primary"
                @click="handleAdd"
              >
                {{ $t('pages.ai.prompt.addTitle') }}
              </Button>
              <Dropdown
                v-access:code="['ai:prompt:add']"
                :menu="{
                  items: templateMenuItems,
                  onClick: ({ key }) => handleAddFromTemplate(String(key)),
                }"
                :trigger="['click']"
              >
                <Button :icon="h(DownOutlined)">
                  {{ $t('pages.ai.prompt.templatePickTitle') }}
                </Button>
              </Dropdown>
              <Button
                v-if="viewMode === 'table'"
                v-access:code="['ai:prompt:remove']"
                :icon="h(DeleteOutlined)"
                danger
                :disabled="checkedRows.length === 0"
                type="primary"
                @click="handleMultiDelete"
              >
                {{ $t('pages.ai.prompt.batchDelete') }}
              </Button>
            </div>
          </template>
        </PromptSearchForm>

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
                {{ $t('pages.ai.prompt.listTitle') }}
              </div>
            </template>
            <template #empty>
              <div class="text-muted-foreground py-10 text-sm">
                {{ $t('pages.ai.prompt.empty') }}
              </div>
            </template>
            <template #action="{ row }">
              <Space>
                <action-button @click="handleDetail(row)">
                  {{ $t('pages.ai.prompt.detailOpen') }}
                </action-button>
                <action-button
                  v-access:code="['ai:prompt:edit']"
                  @click="handleEdit(row)"
                >
                  {{ $t('pages.common.edit') }}
                </action-button>
                <Popconfirm
                  placement="left"
                  :title="
                    (row.referencePublished ?? 0) > 0
                      ? `${$t('pages.ai.prompt.deleteConfirm')}${$t('pages.ai.prompt.deletePublishedTip')}`
                      : $t('pages.ai.prompt.deleteConfirm')
                  "
                  @confirm="handleDelete(row)"
                >
                  <action-button
                    v-access:code="['ai:prompt:remove']"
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

          <div v-else class="flex h-full flex-col gap-3 overflow-auto p-3">
            <div class="min-h-0 flex-1">
              <Spin :spinning="cardLoading">
                <div
                  v-if="!cardLoading && cardRows.length === 0"
                  class="text-muted-foreground py-10 text-sm"
                >
                  {{ $t('pages.ai.prompt.empty') }}
                </div>
                <div
                  v-else-if="cardRows.length > 0"
                  class="grid grid-cols-1 gap-3 sm:grid-cols-2 lg:grid-cols-3 2xl:grid-cols-4"
                >
                  <AiPromptCard
                    v-for="record in cardRows"
                    :key="record.id"
                    :record="record"
                    @detail="handleDetail"
                    @edit="handleEdit"
                    @remove="handleDelete"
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
                  {{ $t('pages.ai.prompt.previousPage') }}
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
                  {{ $t('pages.ai.prompt.nextPage') }}
                </Button>
              </Space>
            </div>
          </div>
        </div>
      </div>
    </Spin>
    <PromptModalComponent @reload="() => refresh()" />
    <PromptDetailComponent @reload="() => refresh()" />
  </Page>
</template>
