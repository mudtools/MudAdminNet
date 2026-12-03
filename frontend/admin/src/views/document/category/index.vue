<script setup lang="ts">
import type {
  DocumentCategory,
  DocumentCategoryPayload,
  DocumentCategoryUpdatePayload,
} from '@/api/document/model';
import type { FormInstance } from 'antdv-next';

import { computed, onMounted, ref } from 'vue';

import {
  documentCategoryCreate,
  documentCategoryRemove,
  documentCategoryTree,
  documentCategoryUpdate,
} from '@/api/document';
import { Page } from '@/components';
import { useAccess } from '@/components/access';
import {
  buildCategoryTree,
  errorMessage,
  flattenCategories,
} from '@/views/document/shared';
import { FORM_LABEL_COL, formatDateTime } from '@mud/foundation';
import {
  Alert,
  Button,
  ColorPicker,
  Empty,
  Form,
  FormItem,
  Input,
  InputNumber,
  message,
  Modal,
  Popconfirm,
  Space,
  Spin,
  Table,
  Tag,
  TextArea,
  TreeSelect,
} from 'antdv-next';

defineOptions({ name: 'DocumentCategory' });

const { hasAccessByCodes } = useAccess();
const canAdd = hasAccessByCodes(['document:category:add']);
const canEdit = hasAccessByCodes(['document:category:edit']);
const canRemove = hasAccessByCodes(['document:category:remove']);

const rows = ref<DocumentCategory[]>([]);
const flatRows = ref<DocumentCategory[]>([]);
const expandedKeys = ref<string[]>([]);
const loading = ref(false);
const error = ref('');
const formOpen = ref(false);
const saving = ref(false);
const editing = ref<DocumentCategory | null>(null);
const formRef = ref<FormInstance>();
const formData = ref<DocumentCategoryPayload>(emptyForm());

const columns = [
  { title: '分类名称', dataIndex: 'name', key: 'name', minWidth: 220 },
  { title: '编码', dataIndex: 'code', key: 'code', width: 160 },
  { title: '颜色', dataIndex: 'color', key: 'color', width: 100 },
  { title: '图标', dataIndex: 'icon', key: 'icon', width: 120 },
  { title: '排序', dataIndex: 'sort', key: 'sort', width: 80 },
  {
    title: '描述',
    dataIndex: 'description',
    key: 'description',
    minWidth: 200,
  },
  { title: '更新时间', dataIndex: 'updateTime', key: 'updateTime', width: 170 },
  { title: '操作', key: 'action', width: 190 },
];

const rules = {
  name: [
    { required: true, message: '请输入分类名称' },
    { max: 100, message: '分类名称不能超过 100 个字符' },
  ],
  code: [
    { required: true, message: '请输入分类编码' },
    {
      pattern: /^[A-Za-z0-9_-]+$/,
      message: '分类编码仅支持字母、数字、下划线和连字符',
    },
    { max: 64, message: '分类编码不能超过 64 个字符' },
  ],
  sort: [{ required: true, message: '请输入排序值' }],
};

const parentTreeData = computed(() => {
  const withoutBranch = (items: DocumentCategory[]): any[] =>
    items
      .filter((item) => item.id !== editing.value?.id)
      .map((item) => ({
        children: item.children?.length
          ? withoutBranch(item.children)
          : undefined,
        label: item.name,
        value: String(item.id),
      }));
  return [{ label: '顶级分类', value: '0' }, ...withoutBranch(rows.value)];
});

function emptyForm(): DocumentCategoryPayload {
  return {
    code: '',
    color: '#1677ff',
    description: null,
    icon: null,
    name: '',
    parentId: '0',
    sort: 0,
  };
}

async function load() {
  loading.value = true;
  error.value = '';
  try {
    const result = await documentCategoryTree();
    rows.value = buildCategoryTree(result ?? []);
    flatRows.value = flattenCategories(rows.value);
    expandedKeys.value = flatRows.value
      .filter((item) => item.children?.length)
      .map((item) => String(item.id));
  } catch (caught) {
    error.value = errorMessage(caught, '分类树加载失败');
  } finally {
    loading.value = false;
  }
}

function handleAdd(parent?: DocumentCategory) {
  editing.value = null;
  formData.value = {
    ...emptyForm(),
    parentId: parent ? String(parent.id) : '0',
  };
  formOpen.value = true;
}

function handleEdit(record: DocumentCategory) {
  if (record.isSystem) {
    return;
  }
  editing.value = record;
  formData.value = {
    code: record.code,
    color: record.color || '#1677ff',
    description: record.description ?? null,
    icon: record.icon ?? null,
    name: record.name,
    parentId: String(record.parentId || '0'),
    sort: record.sort,
  };
  formOpen.value = true;
}

function categoryDepth(parentId: string): number {
  const byId = new Map(flatRows.value.map((item) => [String(item.id), item]));
  const visited = new Set<string>();
  let depth = 0;
  let current = byId.get(parentId);
  while (current && !visited.has(String(current.id))) {
    visited.add(String(current.id));
    depth += 1;
    if (String(current.parentId || '0') === '0') {
      break;
    }
    current = byId.get(String(current.parentId));
  }
  return depth;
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
  const nextDepth = categoryDepth(formData.value.parentId) + 1;
  if (nextDepth > 8) {
    message.error('分类最大支持 8 层');
    return;
  }
  saving.value = true;
  try {
    const payload: DocumentCategoryPayload = {
      code: formData.value.code.trim(),
      color: formData.value.color || null,
      description: formData.value.description?.trim() || null,
      icon: formData.value.icon?.trim() || null,
      name: formData.value.name.trim(),
      parentId: formData.value.parentId,
      sort: formData.value.sort,
    };
    if (editing.value) {
      const update: DocumentCategoryUpdatePayload = {
        ...payload,
        id: editing.value.id,
        version: editing.value.version,
      };
      await documentCategoryUpdate(editing.value.id, update);
    } else {
      await documentCategoryCreate(payload);
    }
    message.success('分类保存成功');
    formOpen.value = false;
    await load();
  } catch (caught) {
    message.error(errorMessage(caught, '分类保存失败'));
  } finally {
    saving.value = false;
  }
}

async function handleRemove(record: DocumentCategory) {
  try {
    await documentCategoryRemove(record.id);
    message.success('分类已删除');
    await load();
  } catch (caught) {
    message.error(errorMessage(caught, '分类删除失败'));
  }
}

function handleExpand(expanded: boolean, record: DocumentCategory) {
  const next = new Set(expandedKeys.value);
  if (expanded) {
    next.add(String(record.id));
  } else {
    next.delete(String(record.id));
  }
  expandedKeys.value = [...next];
}

function formatTime(value?: null | string) {
  return formatDateTime(value ?? undefined) || '-';
}

onMounted(load);
</script>

<template>
  <Page :auto-content-height="true">
    <div class="flex h-full flex-col gap-3">
      <div
        class="bg-card flex flex-wrap items-center justify-between gap-3 rounded-lg p-4"
      >
        <div>
          <div class="text-base font-medium">文档分类</div>
          <div class="text-muted-foreground text-xs">
            内置分类只读；自定义分类最多 8 层，有子分类或文档时不可删除。
          </div>
        </div>
        <Space>
          <Button @click="expandedKeys = flatRows.map((item) => item.id)"
            >全部展开</Button
          >
          <Button @click="expandedKeys = []">全部折叠</Button>
          <Button v-if="canAdd" type="primary" @click="handleAdd()"
            >新增分类</Button
          >
        </Space>
      </div>

      <div class="bg-card min-h-0 flex-1 overflow-auto rounded-lg p-3">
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
            :expanded-row-keys="expandedKeys"
            :loading="loading"
            :pagination="false"
            row-key="id"
            size="small"
            @expand="handleExpand"
          >
            <template #bodyCell="{ column, record }">
              <template v-if="column.key === 'name'">
                <div class="flex items-center gap-2">
                  <span class="font-medium">{{ record.name }}</span>
                  <Tag v-if="record.isSystem" color="blue">内置</Tag>
                </div>
              </template>
              <template v-else-if="column.key === 'color'">
                <span class="inline-flex items-center gap-2">
                  <span
                    class="inline-block size-4 rounded border"
                    :style="{ backgroundColor: record.color || 'transparent' }"
                  />
                  {{ record.color || '-' }}
                </span>
              </template>
              <template v-else-if="column.key === 'description'">
                <span class="text-muted-foreground text-xs">{{
                  record.description || '-'
                }}</span>
              </template>
              <template v-else-if="column.key === 'updateTime'">
                {{ formatTime(record.updateTime) }}
              </template>
              <template v-else-if="column.key === 'action'">
                <Space size="small">
                  <Button
                    v-if="canAdd"
                    size="small"
                    type="link"
                    @click="handleAdd(record)"
                  >
                    新增子分类
                  </Button>
                  <Button
                    v-if="canEdit && !record.isSystem"
                    size="small"
                    type="link"
                    @click="handleEdit(record)"
                  >
                    编辑
                  </Button>
                  <Popconfirm
                    v-if="canRemove && !record.isSystem"
                    title="确认删除该分类？有子分类或文档时后端将拒绝删除。"
                    @confirm="handleRemove(record)"
                  >
                    <Button danger size="small" type="link">删除</Button>
                  </Popconfirm>
                  <span
                    v-if="record.isSystem"
                    class="text-muted-foreground text-xs"
                    >只读</span
                  >
                </Space>
              </template>
            </template>
          </Table>
          <Empty
            v-if="!loading && rows.length === 0"
            description="暂无文档分类"
          />
        </Spin>
      </div>
    </div>

    <Modal
      :confirm-loading="saving"
      :open="formOpen"
      :title="editing ? '编辑分类' : '新增分类'"
      width="620px"
      @cancel="formOpen = false"
      @ok="handleSubmit"
    >
      <Form
        ref="formRef"
        :label-col="FORM_LABEL_COL"
        :model="formData"
        :rules="rules"
      >
        <FormItem label="上级分类" name="parentId">
          <TreeSelect
            v-model:value="formData.parentId"
            class="w-full"
            :tree-data="parentTreeData"
            tree-default-expand-all
          />
        </FormItem>
        <FormItem label="分类名称" name="name">
          <Input v-model:value="formData.name" :maxlength="100" allow-clear />
        </FormItem>
        <FormItem label="分类编码" name="code">
          <Input v-model:value="formData.code" :maxlength="64" allow-clear />
        </FormItem>
        <div class="grid grid-cols-1 gap-0 sm:grid-cols-2">
          <FormItem label="图标" name="icon">
            <Input
              v-model:value="formData.icon"
              :maxlength="64"
              allow-clear
              placeholder="如 lucide:folder"
            />
          </FormItem>
          <FormItem label="颜色" name="color">
            <ColorPicker v-model:value="formData.color" />
          </FormItem>
        </div>
        <FormItem label="排序" name="sort">
          <InputNumber v-model:value="formData.sort" :min="0" class="w-full" />
        </FormItem>
        <FormItem label="描述" name="description">
          <TextArea
            v-model:value="formData.description"
            :maxlength="500"
            :rows="3"
            allow-clear
          />
        </FormItem>
      </Form>
    </Modal>
  </Page>
</template>
