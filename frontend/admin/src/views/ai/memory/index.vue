<script setup lang="ts">
import type { AiMemoryItem, AiMemoryType } from '@mud/contracts/ai';
import type { Dayjs } from 'dayjs';
import type { VxeGridInstance, VxeGridListeners } from 'vxe-table';

import { computed, h, onMounted, reactive, ref, useTemplateRef } from 'vue';

import {
  aiMemoryBatchRemove,
  aiMemoryCreate,
  aiMemoryList,
  aiMemoryQuota,
  aiMemoryRemove,
  aiMemoryUpdate,
} from '@/api/ai/memory';
import { Page } from '@/components';
import {
  resolveQueryFormValues,
  useTableQuery,
  withDefaultVxeGridOptions,
} from '@/components/vxe-table';
import { PlusOutlined, ReloadOutlined } from '@antdv-next/icons';
import { dateCell, parseDate } from '@mud/foundation';
import { useI18n } from '@mud/ui/locales';
import {
  Button,
  DatePicker,
  Form,
  FormItem,
  Input,
  InputNumber,
  Modal,
  Popconfirm,
  Progress,
  Select,
  Spin,
  Tag,
  TextArea,
} from 'antdv-next';
import { VxeGrid } from 'vxe-table';

import {
  buildCreatePayload,
  buildUpdatePayload,
  formatExpireTime,
  isExpireTimeInFuture,
  memoryStatusMeta,
  memoryTypeLabelKey,
} from './helpers';
import MemoryDetail from './memory-detail.vue';
import MemorySearch from './memory-search.vue';

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

/** 记忆类型展示配置；labelKey 由模板/选择器统一翻译。 */
const MEMORY_TYPES: {
  labelKey: string;
  value: AiMemoryType;
}[] = [
  { labelKey: 'pages.ai.memory.typePreference', value: 'preference' },
  { labelKey: 'pages.ai.memory.typeFact', value: 'fact' },
  { labelKey: 'pages.ai.memory.typeTask', value: 'task' },
  { labelKey: 'pages.ai.memory.typeOther', value: 'other' },
];

const memoryTypeOptions = computed(() =>
  MEMORY_TYPES.map((item) => ({
    label: t(item.labelKey),
    value: item.value,
  })),
);

const searchFormRef = ref<InstanceType<typeof MemorySearch>>();
const tableRef = useTemplateRef<VxeGridInstance<AiMemoryItem>>('tableRef');
const tableLoading = ref(false);
const checkedRows = ref<AiMemoryItem[]>([]);
const quota = reactive({ used: 0, limit: 0 });

const gridOptions = withDefaultVxeGridOptions<AiMemoryItem>({
  checkboxConfig: { highlight: true, reserve: true },
  columns: [
    { type: 'checkbox', width: 48 },
    {
      type: 'seq',
      title: 'pages.ai.memory.columnSeq',
      width: 60,
      align: 'center',
    },
    {
      title: 'pages.ai.memory.columnType',
      field: 'memoryType',
      width: 90,
      align: 'center',
      slots: { default: 'memoryType' },
    },
    {
      title: 'pages.ai.memory.columnStatus',
      field: 'status',
      width: 100,
      align: 'center',
      slots: { default: 'status' },
    },
    {
      title: 'pages.ai.memory.columnContent',
      field: 'content',
      minWidth: 240,
      showOverflow: 'tooltip',
    },
    {
      title: 'pages.ai.memory.columnKeywords',
      field: 'keywords',
      width: 160,
      showOverflow: 'tooltip',
    },
    {
      title: 'pages.ai.memory.columnImportance',
      field: 'importance',
      width: 150,
      align: 'center',
      slots: { default: 'importance' },
    },
    {
      title: 'pages.ai.memory.columnExpireTime',
      field: 'expireTime',
      width: 170,
      slots: { default: 'expire' },
    },
    {
      title: 'pages.ai.memory.columnUpdateTime',
      field: 'updateTime',
      width: 170,
      formatter: dateCell,
    },
    {
      title: 'pages.ai.memory.columnAction',
      field: 'action',
      fixed: 'right',
      width: 200,
      resizable: false,
      slots: { default: 'action' },
    },
  ],
  height: 'auto',
  keepSource: true,
  pagerConfig: {},
  proxyConfig: {
    showLoading: false,
    ajax: {
      query: async ({ page }, formValues) => {
        const values = await resolveQueryFormValues(searchFormRef, formValues);
        const keyword = String(values.keyword ?? '').trim();
        tableLoading.value = true;
        try {
          return await aiMemoryList({
            keyword: keyword || undefined,
            memoryType: values.memoryType || undefined,
            pageNum: page.currentPage,
            pageSize: page.pageSize,
            status: values.status || undefined,
          });
        } finally {
          tableLoading.value = false;
        }
      },
    },
  },
  rowConfig: { keyField: 'id' },
  toolbarConfig: { slots: { buttons: 'toolbar-left', tools: 'toolbar-right' } },
  id: 'ai-memory-index',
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

/** 配额为旁路展示，失败不影响列表。 */
async function loadQuota() {
  try {
    const result = await aiMemoryQuota();
    quota.used = Number(result.used ?? 0);
    quota.limit = Number(result.limit ?? 0);
  } catch {
    // 配额旁路：忽略
  }
}

function getCheckedRows() {
  const table = tableRef.value;
  if (!table) {
    return [];
  }
  return [
    ...table.getCheckboxRecords(),
    ...table.getCheckboxReserveRecords(),
  ] as AiMemoryItem[];
}

function syncCheckedRows() {
  checkedRows.value = getCheckedRows();
}

/** 增/删后回到第一页并刷新配额，避免空页与"看不到新记录"。 */
function refreshAfterMutation() {
  tableRef.value?.commitProxy('reload');
  void loadQuota();
}

const modalOpen = ref(false);
const saving = ref(false);
const editingId = ref<null | number | string>(null);
const form = reactive<{
  content: string;
  expireTime: Dayjs | null;
  importance: number;
  keywords: string;
  memoryType: AiMemoryType;
}>({
  content: '',
  expireTime: null,
  importance: 5,
  keywords: '',
  memoryType: 'fact',
});

function openCreate() {
  editingId.value = null;
  form.memoryType = 'fact';
  form.content = '';
  form.keywords = '';
  form.importance = 5;
  form.expireTime = null;
  modalOpen.value = true;
}

function openEdit(row: AiMemoryItem) {
  editingId.value = row.id;
  form.memoryType = row.memoryType;
  form.content = row.content;
  form.keywords = row.keywords ?? '';
  form.importance = row.importance;
  form.expireTime = parseDate(row.expireTime ?? undefined) ?? null;
  modalOpen.value = true;
}

async function handleSave() {
  if (!form.content.trim()) {
    window.modal.error({
      title: t('pages.ai.memory.saveBlockedTitle'),
      content: t('pages.ai.memory.contentRequired'),
    });
    return;
  }
  if (!isExpireTimeInFuture(form.expireTime)) {
    window.modal.error({
      title: t('pages.ai.memory.saveBlockedTitle'),
      content: t('pages.ai.memory.expireTimeMustBeFuture'),
    });
    return;
  }
  saving.value = true;
  try {
    if (editingId.value === null) {
      const result = await aiMemoryCreate(buildCreatePayload(form));
      if (result.merged) {
        window.message.info(
          t('pages.ai.memory.mergedHint', { id: String(result.id) }),
        );
      } else {
        window.message.success(t('pages.ai.memory.createdHint'));
      }
    } else {
      await aiMemoryUpdate(editingId.value, buildUpdatePayload(form));
    }
    modalOpen.value = false;
    refreshAfterMutation();
  } finally {
    saving.value = false;
  }
}

const detailOpen = ref(false);
const detailRow = ref<AiMemoryItem | null>(null);

function openDetail(row: AiMemoryItem) {
  detailRow.value = row;
  detailOpen.value = true;
}

async function handleDelete(row: AiMemoryItem) {
  await aiMemoryRemove(row.id);
  tableRef.value?.setCheckboxRow(row, false);
  refreshAfterMutation();
}

function handleBatchForget() {
  const records = getCheckedRows();
  if (records.length === 0) {
    return;
  }
  window.modal.confirm({
    title: t('pages.ai.memory.batchForget'),
    content: t('pages.ai.memory.batchForgetConfirm', {
      count: records.length,
    }),
    okText: t('pages.ai.memory.forgetOk'),
    okType: 'danger',
    cancelText: t('pages.common.cancel'),
    onOk: async () => {
      await aiMemoryBatchRemove(records.map((item) => item.id));
      tableRef.value?.clearCheckboxRow();
      tableRef.value?.clearCheckboxReserve();
      refreshAfterMutation();
    },
  });
}

onMounted(loadQuota);
</script>

<template>
  <Page :auto-content-height="true">
    <Spin
      :delay="200"
      size="large"
      :spinning="tableLoading"
      :styles="{ root: { height: '100%' }, container: { height: '100%' } }"
    >
      <div class="flex h-full flex-col gap-3">
        <MemorySearch
          ref="searchFormRef"
          @reset="() => reload()"
          @submit="() => query()"
        >
          <template #toolbar>
            <div class="flex min-w-0 flex-wrap items-center gap-2">
              <Button
                v-access:code="['ai:memory:edit']"
                :icon="h(PlusOutlined)"
                type="primary"
                @click="openCreate"
              >
                {{ $t('pages.common.add') }}
              </Button>
              <Button
                v-access:code="['ai:memory:edit']"
                danger
                :disabled="checkedRows.length === 0"
                @click="handleBatchForget"
              >
                {{ $t('pages.ai.memory.batchForget') }}
              </Button>
              <Button :icon="h(ReloadOutlined)" @click="() => reload()">
                {{ $t('pages.common.refresh') }}
              </Button>
            </div>
          </template>
        </MemorySearch>

        <div class="bg-card min-h-0 flex-1 overflow-hidden rounded-lg">
          <VxeGrid
            ref="tableRef"
            v-bind="gridOptions"
            v-on="gridEvents"
            class="pt-0 pb-2"
          >
            <template #toolbar-left>
              <div class="flex items-baseline gap-2">
                <span class="text-[16px] font-medium">
                  {{ $t('pages.ai.memory.listTitle') }}
                </span>
                <span class="text-muted-foreground text-xs">
                  {{
                    $t('pages.ai.memory.quotaText', {
                      used: quota.used,
                      limit: quota.limit,
                    })
                  }}
                </span>
              </div>
            </template>
            <template #memoryType="{ row }">
              <Tag>{{ $t(memoryTypeLabelKey(row.memoryType)) }}</Tag>
            </template>
            <template #status="{ row }">
              <Tag :color="memoryStatusMeta(row).color">
                {{ $t(memoryStatusMeta(row).labelKey) }}
              </Tag>
            </template>
            <template #importance="{ row }">
              <Progress
                :percent="row.importance * 10"
                :show-info="true"
                size="small"
              />
            </template>
            <template #expire="{ row }">
              {{
                formatExpireTime(row.expireTime, $t('pages.ai.memory.longTerm'))
              }}
            </template>
            <template #action="{ row }">
              <div class="flex gap-1">
                <Button size="small" type="link" @click="openDetail(row)">
                  {{ $t('pages.ai.memory.viewDetail') }}
                </Button>
                <Button
                  v-access:code="['ai:memory:edit']"
                  size="small"
                  type="link"
                  @click="openEdit(row)"
                >
                  {{ $t('pages.common.edit') }}
                </Button>
                <Popconfirm
                  placement="left"
                  :title="$t('pages.ai.memory.forgetContent')"
                  @confirm="handleDelete(row)"
                >
                  <Button
                    v-access:code="['ai:memory:edit']"
                    danger
                    size="small"
                    type="link"
                    @click.stop=""
                  >
                    {{ $t('pages.ai.memory.forgetOk') }}
                  </Button>
                </Popconfirm>
              </div>
            </template>
            <template #empty>
              <div class="text-muted-foreground py-10 text-sm">
                {{ $t('pages.ai.memory.emptyHint') }}
              </div>
            </template>
          </VxeGrid>
        </div>
      </div>
    </Spin>

    <Modal
      v-model:open="modalOpen"
      :confirm-loading="saving"
      :title="
        editingId === null
          ? $t('pages.ai.memory.createTitle')
          : $t('pages.ai.memory.editTitle')
      "
      width="560px"
      @ok="handleSave"
    >
      <Form layout="vertical">
        <FormItem :label="$t('pages.ai.memory.typeLabel')">
          <Select
            v-model:value="form.memoryType"
            :disabled="editingId !== null"
            :options="memoryTypeOptions"
          />
        </FormItem>
        <FormItem :label="$t('pages.ai.memory.contentLabel')" required>
          <TextArea
            v-model:value="form.content"
            :maxlength="2000"
            :rows="4"
            :placeholder="$t('pages.ai.memory.contentPlaceholder')"
            show-count
          />
        </FormItem>
        <FormItem
          :label="$t('pages.ai.memory.keywordsLabel')"
          :tooltip="$t('pages.ai.memory.keywordsExtra')"
        >
          <Input
            v-model:value="form.keywords"
            :maxlength="200"
            allow-clear
            :placeholder="$t('pages.ai.memory.keywordsPlaceholder')"
          />
        </FormItem>
        <FormItem
          :label="$t('pages.ai.memory.importanceLabel')"
          :tooltip="$t('pages.ai.memory.importanceExtra')"
        >
          <InputNumber
            v-model:value="form.importance"
            class="w-full"
            :max="10"
            :min="0"
          />
        </FormItem>
        <FormItem
          :label="$t('pages.ai.memory.expireTimeLabel')"
          :tooltip="$t('pages.ai.memory.expireTimeExtra')"
        >
          <DatePicker v-model:value="form.expireTime" allow-clear show-time />
        </FormItem>
      </Form>
    </Modal>

    <MemoryDetail v-model:open="detailOpen" :record="detailRow" />
  </Page>
</template>
