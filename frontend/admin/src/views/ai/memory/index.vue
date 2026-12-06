<script setup lang="ts">
import type { AiMemoryItem, AiMemoryType } from '@mud/contracts/ai';
import type { VxeGridInstance } from 'vxe-table';

import { computed, h, reactive, ref, useTemplateRef } from 'vue';

import {
  aiMemoryCreate,
  aiMemoryList,
  aiMemoryRemove,
  aiMemoryUpdate,
} from '@/api/ai/memory';
import { Page } from '@/components';
import { withDefaultVxeGridOptions } from '@/components/vxe-table';
import { PlusOutlined, ReloadOutlined } from '@antdv-next/icons';
import { dateCell } from '@mud/foundation';
import { useI18n } from '@mud/ui/locales';
import {
  Button,
  DatePicker,
  Form,
  FormItem,
  Input,
  InputNumber,
  Modal,
  Select,
  Spin,
  Tag,
  TextArea,
} from 'antdv-next';
import { VxeGrid } from 'vxe-table';

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

/** 记忆类型展示配置；labelKey 由模板/选择器统一翻译。 */
const MEMORY_TYPES: {
  color: string;
  labelKey: string;
  value: AiMemoryType;
}[] = [
  {
    color: 'blue',
    labelKey: 'pages.ai.memory.typePreference',
    value: 'preference',
  },
  { color: 'green', labelKey: 'pages.ai.memory.typeFact', value: 'fact' },
  { color: 'orange', labelKey: 'pages.ai.memory.typeTask', value: 'task' },
  { color: 'default', labelKey: 'pages.ai.memory.typeOther', value: 'other' },
];

const memoryTypeMap = new Map(MEMORY_TYPES.map((item) => [item.value, item]));
const memoryTypeOptions = computed(() =>
  MEMORY_TYPES.map((item) => ({
    label: t(item.labelKey),
    value: item.value,
  })),
);

const tableRef = useTemplateRef<VxeGridInstance<AiMemoryItem>>('tableRef');
const tableLoading = ref(false);

const gridOptions = withDefaultVxeGridOptions<AiMemoryItem>({
  columns: [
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
      title: 'pages.ai.memory.columnContent',
      field: 'content',
      minWidth: 280,
      showOverflow: true,
    },
    {
      title: 'pages.ai.memory.columnKeywords',
      field: 'keywords',
      width: 180,
      showOverflow: true,
    },
    {
      title: 'pages.ai.memory.columnImportance',
      field: 'importance',
      width: 90,
      align: 'center',
    },
    {
      title: 'pages.ai.memory.columnExpireTime',
      field: 'expireTime',
      width: 170,
      slots: {
        default: ({ row }) => row.expireTime || t('pages.ai.memory.longTerm'),
      },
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
      width: 140,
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
      query: async ({ page }) => {
        tableLoading.value = true;
        try {
          return await aiMemoryList({
            pageNum: page.currentPage,
            pageSize: page.pageSize,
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

const modalOpen = ref(false);
const saving = ref(false);
const editingId = ref<null | number | string>(null);
const form = reactive({
  memoryType: 'fact' as AiMemoryType,
  content: '',
  keywords: '',
  importance: 5,
  expireTime: null as null | string,
});

function reload() {
  tableRef.value?.commitProxy('query');
}

/** 类型标签（模板中避免 TS 断言语法） */
function memoryTypeTag(row: AiMemoryItem) {
  return memoryTypeMap.get(row.memoryType);
}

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
  form.expireTime = row.expireTime ?? null;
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
  saving.value = true;
  try {
    if (editingId.value === null) {
      await aiMemoryCreate({
        memoryType: form.memoryType,
        content: form.content.trim(),
        keywords: form.keywords.trim() || null,
        importance: form.importance,
        expireTime: form.expireTime,
      });
    } else {
      await aiMemoryUpdate(editingId.value, {
        content: form.content.trim(),
        keywords: form.keywords.trim() || null,
        importance: form.importance,
        expireTime: form.expireTime,
      });
    }
    modalOpen.value = false;
    reload();
  } finally {
    saving.value = false;
  }
}

function handleDelete(row: AiMemoryItem) {
  window.modal.confirm({
    title: t('pages.ai.memory.forgetTitle'),
    content: t('pages.ai.memory.forgetContent'),
    okText: t('pages.ai.memory.forgetOk'),
    okType: 'danger',
    cancelText: t('pages.common.cancel'),
    onOk: async () => {
      await aiMemoryRemove(row.id);
      reload();
    },
  });
}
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
        <div class="bg-card flex-1 overflow-hidden rounded-lg">
          <VxeGrid ref="tableRef" v-bind="gridOptions" class="pt-0 pb-2">
            <template #toolbar-left>
              <div class="text-[16px] font-medium">
                {{ $t('pages.ai.memory.listTitle') }}
              </div>
            </template>
            <template #toolbar-right>
              <Button
                v-access:code="['ai:memory:edit']"
                :icon="h(PlusOutlined)"
                type="primary"
                @click="openCreate"
              >
                {{ $t('pages.common.add') }}
              </Button>
              <Button :icon="h(ReloadOutlined)" @click="reload">
                {{ $t('pages.common.refresh') }}
              </Button>
            </template>
            <template #memoryType="{ row }">
              <Tag v-if="memoryTypeTag(row)" :color="memoryTypeTag(row)?.color">
                {{ $t(memoryTypeTag(row)!.labelKey) }}
              </Tag>
              <span v-else>{{ row.memoryType }}</span>
            </template>
            <template #action="{ row }">
              <div class="flex gap-1">
                <Button
                  v-access:code="['ai:memory:edit']"
                  size="small"
                  type="link"
                  @click="openEdit(row)"
                >
                  {{ $t('pages.common.edit') }}
                </Button>
                <Button
                  v-access:code="['ai:memory:edit']"
                  danger
                  size="small"
                  type="link"
                  @click="handleDelete(row)"
                >
                  {{ $t('pages.ai.memory.forgetOk') }}
                </Button>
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
          <DatePicker
            v-model:value="form.expireTime"
            allow-clear
            class="w-full"
            show-time
            value-format="YYYY-MM-DDTHH:mm:ss"
          />
        </FormItem>
      </Form>
    </Modal>
  </Page>
</template>
