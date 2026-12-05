<script setup lang="ts">
import type { AiMemoryItem, AiMemoryType } from '@mud/contracts/ai';
import type { VxeGridInstance } from 'vxe-table';

import { h, reactive, ref, useTemplateRef } from 'vue';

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

const memoryTypeOptions: {
  color: string;
  label: string;
  value: AiMemoryType;
}[] = [
  { color: 'blue', label: '偏好', value: 'preference' },
  { color: 'green', label: '事实', value: 'fact' },
  { color: 'orange', label: '任务', value: 'task' },
  { color: 'default', label: '其他', value: 'other' },
];

const memoryTypeMap = new Map(
  memoryTypeOptions.map((item) => [item.value, item]),
);

const tableRef = useTemplateRef<VxeGridInstance<AiMemoryItem>>('tableRef');
const tableLoading = ref(false);

const gridOptions = withDefaultVxeGridOptions<AiMemoryItem>({
  columns: [
    { type: 'seq', title: '序号', width: 60, align: 'center' },
    {
      title: '类型',
      field: 'memoryType',
      width: 90,
      align: 'center',
      slots: { default: 'memoryType' },
    },
    { title: '内容', field: 'content', minWidth: 280, showOverflow: true },
    { title: '关键词', field: 'keywords', width: 180, showOverflow: true },
    {
      title: '重要度',
      field: 'importance',
      width: 90,
      align: 'center',
    },
    {
      title: '过期时间',
      field: 'expireTime',
      width: 170,
      slots: {
        default: ({ row }) => row.expireTime || '长期',
      },
    },
    { title: '更新时间', field: 'updateTime', width: 170, formatter: dateCell },
    {
      title: '操作',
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
      title: '无法保存',
      content: '记忆内容不能为空',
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
    title: '遗忘记忆',
    content: '删除后该记忆不再参与后续对话召回，确认继续吗？',
    okText: '遗忘',
    okType: 'danger',
    cancelText: '取消',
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
              <div class="text-[16px] font-medium">AI 记忆</div>
            </template>
            <template #toolbar-right>
              <Button
                v-access:code="['ai:memory:edit']"
                :icon="h(PlusOutlined)"
                type="primary"
                @click="openCreate"
              >
                新增
              </Button>
              <Button :icon="h(ReloadOutlined)" @click="reload">刷新</Button>
            </template>
            <template #memoryType="{ row }">
              <Tag v-if="memoryTypeTag(row)" :color="memoryTypeTag(row)?.color">
                {{ memoryTypeTag(row)?.label }}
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
                  编辑
                </Button>
                <Button
                  v-access:code="['ai:memory:edit']"
                  danger
                  size="small"
                  type="link"
                  @click="handleDelete(row)"
                >
                  遗忘
                </Button>
              </div>
            </template>
            <template #empty>
              <div class="text-muted-foreground py-10 text-sm">
                暂无记忆。开启对话记忆后，助手会在这里记录你的偏好、事实与任务约束。
              </div>
            </template>
          </VxeGrid>
        </div>
      </div>
    </Spin>

    <Modal
      v-model:open="modalOpen"
      :confirm-loading="saving"
      :title="editingId === null ? '新增记忆' : '更正记忆'"
      width="560px"
      @ok="handleSave"
    >
      <Form layout="vertical">
        <FormItem label="类型">
          <Select
            v-model:value="form.memoryType"
            :disabled="editingId !== null"
            :options="memoryTypeOptions"
          />
        </FormItem>
        <FormItem label="内容" required>
          <TextArea
            v-model:value="form.content"
            :maxlength="2000"
            :rows="4"
            placeholder="例如：回答时先给结论，再给依据"
            show-count
          />
        </FormItem>
        <FormItem label="关键词" extra="用于关键词召回与近似去重，逗号分隔">
          <Input
            v-model:value="form.keywords"
            :maxlength="200"
            allow-clear
            placeholder="例如：回答风格,结论先行"
          />
        </FormItem>
        <FormItem label="重要度" extra="0–10，越高越优先召回">
          <InputNumber
            v-model:value="form.importance"
            class="w-full"
            :max="10"
            :min="0"
          />
        </FormItem>
        <FormItem label="过期时间" extra="留空表示长期有效">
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
