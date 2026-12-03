<script setup lang="ts">
import type {
  DocumentTag,
  DocumentTagPayload,
  DocumentTagUpdatePayload,
} from '@/api/document/model';
import type { FormInstance } from 'antdv-next';
import type { VxeGridInstance, VxeGridProps } from 'vxe-table';

import { ref, useTemplateRef } from 'vue';

import {
  documentTagCreate,
  documentTagList,
  documentTagRemove,
  documentTagUpdate,
} from '@/api/document';
import { Page } from '@/components';
import { useAccess } from '@/components/access';
import {
  resolveQueryFormValues,
  useTableQuery,
  withDefaultVxeGridOptions,
} from '@/components/vxe-table';
import { errorMessage } from '@/views/document/shared';
import { FORM_LABEL_COL, formatDateTime } from '@mud/foundation';
import {
  Button,
  ColorPicker,
  Form,
  FormItem,
  Input,
  message,
  Modal,
  Popconfirm,
  Space,
  Spin,
} from 'antdv-next';
import { VxeGrid } from 'vxe-table';

import TagSearch from './tag-search.vue';

defineOptions({ name: 'DocumentTag' });

const { hasAccessByCodes } = useAccess();
const canAdd = hasAccessByCodes(['document:tag:add']);
const canEdit = hasAccessByCodes(['document:tag:edit']);
const canRemove = hasAccessByCodes(['document:tag:remove']);

const searchFormRef = ref<InstanceType<typeof TagSearch>>();
const tableLoading = ref(false);

const columns: VxeGridProps['columns'] = [
  {
    field: 'name',
    title: '标签名称',
    minWidth: 180,
    align: 'left',
    slots: { default: 'name' },
  },
  {
    field: 'color',
    title: '颜色',
    width: 140,
    slots: { default: 'color' },
    resizable: false,
  },
  {
    field: 'useCount',
    title: '使用数量',
    width: 110,
    resizable: false,
  },
  {
    field: 'createTime',
    title: '创建时间',
    width: 170,
    slots: { default: 'createTime' },
  },
  {
    field: 'updateTime',
    title: '更新时间',
    width: 170,
    slots: { default: 'updateTime' },
  },
  {
    field: 'action',
    title: '操作',
    width: 'auto',
    fixed: 'right',
    resizable: false,
    slots: { default: 'action' },
  },
];

const gridOptions = withDefaultVxeGridOptions<DocumentTag>({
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
          return await documentTagList({
            keyword: String(values.keyword ?? '').trim() || undefined,
            pageNum: page.currentPage,
            pageSize: page.pageSize,
          });
        } finally {
          tableLoading.value = false;
        }
      },
    },
  },
  rowConfig: {
    keyField: 'id',
  },
  toolbarConfig: {
    slots: {
      buttons: 'toolbar-left',
    },
  },
  id: 'document-tag-index',
});

const tableRef = useTemplateRef<VxeGridInstance<DocumentTag>>('tableRef');
const { query, reload } = useTableQuery(searchFormRef, tableRef);

const formOpen = ref(false);
const saving = ref(false);
const editing = ref<DocumentTag | null>(null);
const formRef = ref<FormInstance>();
const formData = ref<DocumentTagPayload>({ color: '#1677ff', name: '' });

const rules = {
  name: [
    { required: true, message: '请输入标签名称' },
    { max: 50, message: '标签名称不能超过 50 个字符' },
  ],
  color: [{ required: true, message: '请选择标签颜色' }],
};

function handleAdd() {
  editing.value = null;
  formData.value = { color: '#1677ff', name: '' };
  formOpen.value = true;
}

function handleEdit(record: DocumentTag) {
  editing.value = record;
  formData.value = { color: record.color, name: record.name };
  formOpen.value = true;
}

async function validateForm(): Promise<boolean> {
  try {
    await formRef.value?.validate?.();
    return true;
  } catch {
    return false;
  }
}

async function handleSubmit() {
  if (!(await validateForm())) {
    return;
  }
  saving.value = true;
  try {
    const payload: DocumentTagPayload = {
      color: formData.value.color,
      name: formData.value.name.trim(),
    };
    if (editing.value) {
      const update: DocumentTagUpdatePayload = {
        ...payload,
        id: editing.value.id,
      };
      await documentTagUpdate(editing.value.id, update);
    } else {
      await documentTagCreate(payload);
    }
    message.success('标签保存成功');
    formOpen.value = false;
    await query();
  } catch (caught) {
    message.error(errorMessage(caught, '标签保存失败'));
  } finally {
    saving.value = false;
  }
}

async function handleRemove(record: DocumentTag) {
  try {
    await documentTagRemove(record.id);
    message.success('标签已删除');
    await query();
  } catch (caught) {
    message.error(errorMessage(caught, '标签删除失败'));
  }
}

function handleSearchSubmit(data: Record<string, any>) {
  reload(data);
}

function handleSearchReset() {
  reload();
}

function formatTime(value?: null | string) {
  return formatDateTime(value ?? undefined) || '-';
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
        <TagSearch
          ref="searchFormRef"
          @reset="handleSearchReset"
          @submit="handleSearchSubmit"
        >
          <template #toolbar>
            <Button v-if="canAdd" type="primary" @click="handleAdd">
              新增标签
            </Button>
          </template>
        </TagSearch>
        <div class="bg-card flex-1 overflow-hidden rounded-lg">
          <VxeGrid ref="tableRef" class="pt-0 pb-2" v-bind="gridOptions">
            <template #toolbar-left>
              <div class="text-[16px] font-medium">标签列表</div>
            </template>
            <template #name="{ row }">
              <span class="font-medium">{{ row.name }}</span>
            </template>
            <template #color="{ row }">
              <span class="inline-flex items-center gap-2">
                <span
                  class="inline-block size-4 rounded border"
                  :style="{ backgroundColor: row.color }"
                />
                {{ row.color }}
              </span>
            </template>
            <template #createTime="{ row }">
              {{ formatTime(row.createTime) }}
            </template>
            <template #updateTime="{ row }">
              {{ formatTime(row.updateTime) }}
            </template>
            <template #action="{ row }">
              <Space size="small">
                <Button
                  v-if="canEdit"
                  size="small"
                  type="link"
                  @click="handleEdit(row)"
                >
                  编辑
                </Button>
                <Popconfirm
                  v-if="canRemove"
                  title="确认删除该标签？仍有文档使用时后端将拒绝删除。"
                  @confirm="handleRemove(row)"
                >
                  <Button danger size="small" type="link">删除</Button>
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

    <Modal
      :confirm-loading="saving"
      :open="formOpen"
      :title="editing ? '编辑标签' : '新增标签'"
      width="480px"
      @cancel="formOpen = false"
      @ok="handleSubmit"
    >
      <Form
        ref="formRef"
        :label-col="FORM_LABEL_COL"
        :model="formData"
        :rules="rules"
      >
        <FormItem label="标签名称" name="name">
          <Input v-model:value="formData.name" allow-clear :maxlength="50" />
        </FormItem>
        <FormItem label="标签颜色" name="color">
          <ColorPicker v-model:value="formData.color" />
        </FormItem>
      </Form>
    </Modal>
  </Page>
</template>
