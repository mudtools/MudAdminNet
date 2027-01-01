<script setup lang="ts">
import type { AiPrompt } from '@/api/ai/prompt/model';
import type { CardActionItem } from '@mud/ui/business/entity-card';
import type { VxeGridInstance, VxeGridListeners } from 'vxe-table';

import type { PromptActionHandlers } from './prompt-actions';

import { computed, h, nextTick, ref, useTemplateRef } from 'vue';

import { aiPromptList, aiPromptRemove } from '@/api/ai/prompt';
import { Page, useVbenDrawer, useVbenModal } from '@/components';
import { useAccess } from '@/components/access';
import {
  resolveQueryFormValues,
  useTableQuery,
  withDefaultVxeGridOptions,
} from '@/components/vxe-table';
import { DeleteOutlined, DownOutlined, PlusOutlined } from '@antdv-next/icons';
import { CardViewPanel } from '@mud/ui/business/card-view-panel';
import { CardActions } from '@mud/ui/business/entity-card';
import { ViewModeSwitch } from '@mud/ui/business/view-mode-switch';
import {
  tablePagerDefaults,
  useDualViewList,
} from '@mud/ui/grid/use-dual-view-list';
import { useI18n } from '@mud/ui/locales';
import { Button, Dropdown, Segmented, Space, Spin } from 'antdv-next';
import { VxeGrid } from 'vxe-table';

import AiPromptCard from './ai-prompt-card.vue';
import { columns } from './data';
import { createPromptActions } from './prompt-actions';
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

const { hasAccessByCodes } = useAccess();
const canEditPrompt = hasAccessByCodes(['ai:prompt:edit']);
const canRemovePrompt = hasAccessByCodes(['ai:prompt:remove']);

/** 选中行对象映射：批量删除需要逐条提供版本号，与共享 selectedKeys 同步维护 */
const selectedRecords = ref<Map<string, AiPrompt>>(new Map());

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
  pagerConfig: { ...tablePagerDefaults },
  proxyConfig: {
    showLoading: false,
    ajax: {
      query: async ({ page }, formValues) => {
        const values = await resolveQueryFormValues(searchFormRef, formValues);
        tableLoading.value = true;
        try {
          const resp = await aiPromptList({
            pageNum: page.currentPage,
            pageSize: page.pageSize,
            ...values,
            isSlot: assetScope.value === 'slot',
          });
          handleTablePageChange({
            pageNum: page.currentPage,
            pageSize: page.pageSize,
          });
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
  toolbarConfig: { slots: { buttons: 'toolbar-left' } },
  id: 'ai-prompt-index',
});

const gridEvents: VxeGridListeners = {
  checkboxAll: (params: { records?: AiPrompt[] }) => {
    const pageRows = (tableRef.value?.getData() ?? []) as AiPrompt[];
    const checked = new Set(
      (params.records ?? []).map((row) => String(row.id)),
    );
    for (const row of pageRows) {
      setRowSelected(row, checked.has(String(row.id)));
    }
  },
  checkboxChange: (params: { checked?: boolean; row?: AiPrompt }) => {
    if (params?.row) {
      setRowSelected(params.row, Boolean(params.checked));
    }
  },
};

const { query, reload } = useTableQuery(
  searchFormRef,
  tableRef,
  () => void nextTick(syncCheckboxFromSelection),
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
  page,
  cardRows,
  cardTotal,
  status,
  refreshing,
  currentValues,
  selectedKeys,
  refresh,
  handleSearchSubmit,
  handleSearchReset,
  handleTablePageChange,
  setViewMode,
  setPage,
  isSelected,
  clearSelection,
  toggleSelection,
} = useDualViewList<AiPrompt>({
  /** 卡片查询只回传后端支持的筛选字段，空值不下发，避免生成空串条件 */
  buildQuery: (values, pageParam) => {
    const keyword = String(values.keyword ?? '').trim();
    const promptKey = String(values.promptKey ?? '').trim();
    const name = String(values.name ?? '').trim();
    return {
      isSlot: assetScope.value === 'slot',
      keyword: keyword || undefined,
      name: name || undefined,
      pageNum: pageParam.pageNum,
      pageSize: pageParam.pageSize,
      promptKey: promptKey || undefined,
    };
  },
  fetch: (params) => aiPromptList(params),
  onError: () => window.message.error(t('pages.ai.prompt.listLoadFailed')),
  table: {
    refresh: () => query(),
    search: (values) => reload(values),
    queryAtPage: async (values, target) => {
      const grid = tableRef.value;
      if (!grid) {
        return;
      }
      await grid.setPageSize(target.pageSize);
      await grid.setCurrentPage(target.pageNum);
      await grid.commitProxy('query', values);
    },
    getPage: () => {
      const grid = tableRef.value;
      if (!grid) {
        return undefined;
      }
      return {
        pageNum: grid.getCurrentPage(),
        pageSize: grid.getPageSize(),
      };
    },
  },
});

const panelStatus = computed<'error' | 'loading' | 'success'>(() =>
  status.value === 'idle' ? 'success' : status.value,
);
const filtersActive = computed(() => {
  const values = currentValues.value;
  return Boolean(
    String(values.keyword ?? '').trim() ||
    String(values.name ?? '').trim() ||
    String(values.promptKey ?? '').trim(),
  );
});

function setRowSelected(row: AiPrompt, checked: boolean) {
  const key = String(row.id);
  const next = new Map(selectedRecords.value);
  if (checked) {
    next.set(key, row);
  } else {
    next.delete(key);
  }
  selectedRecords.value = next;
  toggleSelection(key, checked);
}

function clearCheckedRows() {
  clearSelection();
  selectedRecords.value = new Map();
  tableRef.value?.clearCheckboxRow();
  tableRef.value?.clearCheckboxReserve();
}

/** 切回表格/翻页后，按共享选中态回填当前页勾选框 */
function syncCheckboxFromSelection() {
  const table = tableRef.value;
  if (!table) {
    return;
  }
  const next = new Map(selectedRecords.value);
  for (const row of (table.getData() ?? []) as AiPrompt[]) {
    const key = String(row.id);
    const selected = isSelected(key);
    if (selected) {
      next.set(key, row);
    } else {
      next.delete(key);
    }
    table.setCheckboxRow(row, selected);
  }
  selectedRecords.value = next;
}

/** 切换资产类别：清空跨页选中态，回到第一页按新类别重查 */
async function handleScopeChange(value?: boolean | number | string) {
  if (value === 'asset' || value === 'slot') {
    assetScope.value = value;
  }
  clearCheckedRows();
  await setPage(1, page.pageSize);
}

async function onSearchSubmit(values: Record<string, any>) {
  clearCheckedRows();
  await handleSearchSubmit(values);
}

async function onSearchReset() {
  clearCheckedRows();
  await handleSearchReset();
}

async function handleClearFilters() {
  searchFormRef.value?.resetFields?.();
  await onSearchReset();
}

function onPanelPageChange(nextPageNum: number) {
  if (nextPageNum !== page.pageNum) {
    void setPage(nextPageNum, page.pageSize);
  }
}

function onPanelPageSizeChange(size: number) {
  if (size !== page.pageSize) {
    void setPage(1, size);
  }
}

function onGridPageChange(params: { currentPage: number; pageSize: number }) {
  handleTablePageChange({
    pageNum: params.currentPage,
    pageSize: params.pageSize,
  });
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

async function handleDelete(record: AiPrompt) {
  await aiPromptRemove({
    ids: [record.id],
    versions: [record.version ?? 1],
  });
  setRowSelected(record, false);
  tableRef.value?.setCheckboxRow(record, false);
  await refresh();
}

function handleMultiDelete() {
  const records = selectedKeys.value
    .map((key) => selectedRecords.value.get(String(key)))
    .filter((row): row is AiPrompt => Boolean(row));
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
      clearCheckedRows();
      await refresh();
    },
  });
}

const promptActionHandlers: PromptActionHandlers = {
  canEdit: canEditPrompt,
  canRemove: canRemovePrompt,
  onDelete: handleDelete,
  onDetail: handleDetail,
  onEdit: handleEdit,
  t,
};

function rowActions(row: AiPrompt): CardActionItem[] {
  return createPromptActions(row, promptActionHandlers);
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
      :delay="300"
      :spinning="tableLoading"
      :styles="{ root: { height: '100%' }, container: { height: '100%' } }"
      size="large"
    >
      <div class="flex h-full flex-col gap-3">
        <PromptSearchForm
          ref="searchFormRef"
          @reset="onSearchReset"
          @submit="onSearchSubmit"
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
              <ViewModeSwitch
                :model-value="viewMode"
                @update:model-value="setViewMode"
              />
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
                  :disabled="selectedKeys.length === 0"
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
            @page-change="onGridPageChange"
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
                <CardActions :items="rowActions(row)" />
              </Space>
            </template>
            <template #loading>
              <Spin :spinning="true" size="large" />
            </template>
          </VxeGrid>

          <CardViewPanel
            v-else
            :empty-text="emptyText"
            :filtered="filtersActive"
            :page-num="page.pageNum"
            :page-size="page.pageSize"
            :refreshing="refreshing"
            :rows="cardRows"
            :status="panelStatus"
            :total="cardTotal"
            @clear-filters="handleClearFilters"
            @retry="() => refresh()"
            @update:page-num="onPanelPageChange"
            @update:page-size="onPanelPageSizeChange"
          >
            <template #default="{ record }">
              <AiPromptCard
                :actions="rowActions(record)"
                :record="record"
                :selected="isSelected(String(record.id))"
                @detail="handleDetail"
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
