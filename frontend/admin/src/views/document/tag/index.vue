<script setup lang="ts">
import type {
  DocumentTag,
  DocumentTagPayload,
  DocumentTagUpdatePayload,
} from '@/api/document/model';
import type { FormInstance } from 'antdv-next';

import { onMounted, reactive, ref } from 'vue';

import {
  documentTagCreate,
  documentTagList,
  documentTagRemove,
  documentTagUpdate,
} from '@/api/document';
import { Page } from '@/components';
import { useAccess } from '@/components/access';
import { errorMessage } from '@/views/document/shared';
import { FORM_LABEL_COL, formatDateTime } from '@mud/foundation';
import {
  Alert,
  Button,
  ColorPicker,
  Empty,
  Form,
  FormItem,
  Input,
  message,
  Modal,
  Popconfirm,
  Space,
  Spin,
  Table,
} from 'antdv-next';

defineOptions({ name: 'DocumentTag' });

const { hasAccessByCodes } = useAccess();
const canAdd = hasAccessByCodes(['document:tag:add']);
const canEdit = hasAccessByCodes(['document:tag:edit']);
const canRemove = hasAccessByCodes(['document:tag:remove']);

const rows = ref<DocumentTag[]>([]);
const loading = ref(false);
const error = ref('');
const keyword = ref('');
const page = reactive({ pageNum: 1, pageSize: 20, total: 0 });
const formOpen = ref(false);
const saving = ref(false);
const editing = ref<DocumentTag | null>(null);
const formRef = ref<FormInstance>();
const formData = ref<DocumentTagPayload>({ color: '#1677ff', name: '' });

const columns = [
  { title: '标签名称', dataIndex: 'name', key: 'name', minWidth: 180 },
  { title: '颜色', dataIndex: 'color', key: 'color', width: 140 },
  { title: '使用数量', dataIndex: 'useCount', key: 'useCount', width: 110 },
  { title: '创建时间', dataIndex: 'createTime', key: 'createTime', width: 170 },
  { title: '更新时间', dataIndex: 'updateTime', key: 'updateTime', width: 170 },
  { title: '操作', key: 'action', width: 140 },
];

const rules = {
  name: [
    { required: true, message: '请输入标签名称' },
    { max: 50, message: '标签名称不能超过 50 个字符' },
  ],
  color: [{ required: true, message: '请选择标签颜色' }],
};

async function load() {
  loading.value = true;
  error.value = '';
  try {
    const result = await documentTagList({
      keyword: keyword.value.trim() || undefined,
      pageNum: page.pageNum,
      pageSize: page.pageSize,
    });
    rows.value = result?.rows ?? [];
    page.total = Number(result?.total ?? 0);
    if (rows.value.length === 0 && page.pageNum > 1) {
      page.pageNum -= 1;
      await load();
    }
  } catch (caught) {
    error.value = errorMessage(caught, '标签列表加载失败');
  } finally {
    loading.value = false;
  }
}

function handleSearch() {
  page.pageNum = 1;
  void load();
}

function handleReset() {
  keyword.value = '';
  handleSearch();
}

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
    await load();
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
    await load();
  } catch (caught) {
    message.error(errorMessage(caught, '标签删除失败'));
  }
}

function handleTableChange(pagination: {
  current?: number;
  pageSize?: number;
}) {
  page.pageNum = pagination.current ?? 1;
  page.pageSize = pagination.pageSize ?? 20;
  void load();
}

function formatTime(value?: null | string) {
  return formatDateTime(value ?? undefined) || '-';
}

onMounted(load);
</script>

<template>
  <Page :auto-content-height="true">
    <div class="flex h-full flex-col gap-3">
      <div class="bg-card flex flex-wrap items-center gap-3 rounded-lg p-4">
        <Input
          v-model:value="keyword"
          allow-clear
          placeholder="标签名称"
          style="width: 220px"
          @press-enter="handleSearch"
        />
        <Space>
          <Button type="primary" @click="handleSearch">查询</Button>
          <Button @click="handleReset">重置</Button>
        </Space>
        <Button v-if="canAdd" class="ml-auto" type="primary" @click="handleAdd">
          新增标签
        </Button>
      </div>

      <div class="bg-card min-h-0 flex-1 overflow-hidden rounded-lg p-3">
        <Alert
          v-if="error"
          class="mb-3"
          :message="error"
          type="error"
          show-icon
        />
        <Spin :spinning="loading">
          <Table
            :columns="columns"
            :data-source="rows"
            :loading="loading"
            :pagination="{
              current: page.pageNum,
              pageSize: page.pageSize,
              total: page.total,
              showSizeChanger: true,
              showTotal: (total: number) => `共 ${total} 条`,
            }"
            row-key="id"
            size="small"
            @change="handleTableChange"
          >
            <template #bodyCell="{ column, record }">
              <template v-if="column.key === 'name'">
                <span class="font-medium">{{ record.name }}</span>
              </template>
              <template v-else-if="column.key === 'color'">
                <span class="inline-flex items-center gap-2">
                  <span
                    class="inline-block size-4 rounded border"
                    :style="{ backgroundColor: record.color }"
                  />
                  {{ record.color }}
                </span>
              </template>
              <template v-else-if="column.key === 'createTime'">
                {{ formatTime(record.createTime) }}
              </template>
              <template v-else-if="column.key === 'updateTime'">
                {{ formatTime(record.updateTime) }}
              </template>
              <template v-else-if="column.key === 'action'">
                <Space size="small">
                  <Button
                    v-if="canEdit"
                    size="small"
                    type="link"
                    @click="handleEdit(record)"
                  >
                    编辑
                  </Button>
                  <Popconfirm
                    v-if="canRemove"
                    title="确认删除该标签？仍有文档使用时后端将拒绝删除。"
                    @confirm="handleRemove(record)"
                  >
                    <Button danger size="small" type="link">删除</Button>
                  </Popconfirm>
                </Space>
              </template>
            </template>
          </Table>
          <Empty v-if="!loading && rows.length === 0" description="暂无标签" />
        </Spin>
      </div>
    </div>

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
          <Input v-model:value="formData.name" :maxlength="50" allow-clear />
        </FormItem>
        <FormItem label="标签颜色" name="color">
          <ColorPicker v-model:value="formData.color" />
        </FormItem>
      </Form>
    </Modal>
  </Page>
</template>
