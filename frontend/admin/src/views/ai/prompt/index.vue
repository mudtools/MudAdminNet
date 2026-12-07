<script setup lang="ts">
import type { AiPrompt } from '@/api/ai/prompt/model';
import type { VxeGridInstance, VxeGridListeners } from 'vxe-table';

import { computed, h, ref, useTemplateRef } from 'vue';

import { aiPromptList, aiPromptRemove } from '@/api/ai/prompt';
import { Page, useVbenDrawer, useVbenModal } from '@/components';
import {
  resolveQueryFormValues,
  useTableQuery,
  withDefaultVxeGridOptions,
} from '@/components/vxe-table';
import { DeleteOutlined, DownOutlined, PlusOutlined } from '@antdv-next/icons';
import { CardViewPanel } from '@mud/ui/business/card-view-panel';
import { ViewModeSwitch } from '@mud/ui/business/view-mode-switch';
import { useDualViewList } from '@mud/ui/grid/use-dual-view-list';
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

/** 资产类别：平台槽位是平台内部指令，与智能体提示词资产分开管理 */
const assetScope = ref<'asset' | 'slot'>('asset');

const scopeOptions = computed(() => [
  { label: t('pages.ai.prompt.scopeAsset'), value: 'asset' },
  { label: t('pages.ai.prompt.scopeSlot'), value: 'slot' },
]);

const listTitle = computed(() =>
  assetScope.value === 'slot'
    ? t('pages.ai.prompt.scopeSlot')
    : t('pages.ai.prompt.listTitle'),
);
const emptyText = computed(() =>
  assetScope.value === 'slot'
    ? t('pages.ai.prompt.slotEmpty')
    : t('pages.ai.prompt.empty'),
);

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
            isSlot: assetScope.value === 'slot',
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

/** 卡片与表格共用同一份筛选条件；表格侧交给 vxe 代理查询 */
const {
  viewMode,
  cardRows,
  cardLoading,
  cardPage,
  totalPages,
  loadCards,
  refresh,
  handleSearchSubmit,
  handleSearchReset,
  previousPage,
  nextPage,
} = useDualViewList<AiPrompt>({
  /** 卡片查询只回传后端支持的筛选字段，空值不下发，避免生成空串条件 */
  buildQuery: (values, page) => {
    const keyword = String(values.keyword ?? '').trim();
    const promptKey = String(values.promptKey ?? '').trim();
    const name = String(values.name ?? '').trim();
    return {
      isSlot: assetScope.value === 'slot',
      keyword: keyword || undefined,
      name: name || undefined,
      pageNum: page.pageNum,
      pageSize: page.pageSize,
      promptKey: promptKey || undefined,
    };
  },
  fetch: (params) => aiPromptList(params),
  onError: () => window.message.error(t('pages.ai.prompt.listLoadFailed')),
  // 表格被销毁后选中态失效，清空避免批量删除按钮持有过期行
  onViewChange: (mode) => {
    if (mode === 'card') {
      checkedRows.value = [];
    }
  },
  table: {
    refresh: () => query(),
    search: (values) => reload(values),
  },
});

/** 切换资产类别：清空跨页选中态，回到第一页按新类别重查 */
function handleScopeChange(value?: boolean | number | string) {
  if (value === 'asset' || value === 'slot') {
    assetScope.value = value;
  }
  checkedRows.value = [];
  tableRef.value?.clearCheckboxRow();
  tableRef.value?.clearCheckboxReserve();
  cardPage.pageNum = 1;
  if (viewMode.value === 'table') {
    void reload();
    return;
  }
  void loadCards();
}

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
                v-model:value="assetScope"
                class="shrink-0"
                :options="scopeOptions"
                @change="handleScopeChange"
              />
              <span class="bg-border mx-1 h-5 w-px shrink-0" />
              <ViewModeSwitch v-model="viewMode" />
              <!-- 槽位由种子数据固定提供，不提供新增/模板/批量删除入口 -->
              <template v-if="assetScope === 'asset'">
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
              </template>
            </div>
          </template>
        </PromptSearchForm>

        <p
          v-if="assetScope === 'slot'"
          class="text-muted-foreground shrink-0 text-xs leading-5"
        >
          {{ $t('pages.ai.prompt.slotScopeHint') }}
        </p>

        <div class="bg-card min-h-0 flex-1 overflow-hidden rounded-lg">
          <VxeGrid
            v-if="viewMode === 'table'"
            ref="tableRef"
            v-bind="gridOptions"
            v-on="gridEvents"
            class="pt-0 pb-2"
          >
            <template #toolbar-left>
              <div class="text-[16px] font-medium">{{ listTitle }}</div>
            </template>
            <template #empty>
              <div class="text-muted-foreground py-10 text-sm">
                {{ emptyText }}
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
                <!-- 系统默认提示词不支持删除（后端同源拦截）；纠偏走编辑/恢复内置正文 -->
                <Popconfirm
                  v-if="!row.isSystemPrompt"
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

          <CardViewPanel
            v-else
            :empty-text="emptyText"
            :loading="cardLoading"
            :page-num="cardPage.pageNum"
            :rows="cardRows"
            :total-pages="totalPages"
            @next="nextPage"
            @prev="previousPage"
          >
            <template #default="{ record }">
              <AiPromptCard
                :record="record"
                @detail="handleDetail"
                @edit="handleEdit"
                @remove="handleDelete"
              />
            </template>
          </CardViewPanel>
        </div>
      </div>
    </Spin>
    <PromptModalComponent @reload="() => refresh()" />
    <PromptDetailComponent @reload="() => refresh()" />
  </Page>
</template>
