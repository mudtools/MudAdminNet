<script setup lang="ts">
import type {
  DocumentCategory,
  DocumentCategoryPayload,
  DocumentCategoryUpdatePayload,
} from '@/api/document/model';
import type { FormInstance } from 'antdv-next';
import type { VxeGridInstance, VxeGridProps } from 'vxe-table';

import { computed, nextTick, ref, useTemplateRef } from 'vue';

import {
  documentCategoryCreate,
  documentCategoryRemove,
  documentCategoryTree,
  documentCategoryUpdate,
} from '@/api/document';
import { Page } from '@/components';
import { useAccess } from '@/components/access';
import {
  useTableQuery,
  withDefaultVxeGridOptions,
} from '@/components/vxe-table';
import {
  buildCategoryTree,
  errorMessage,
  flattenCategories,
} from '@/views/document/shared';
import { FORM_LABEL_COL, formatDateTime } from '@mud/foundation';
import {
  Button,
  ColorPicker,
  Form,
  FormItem,
  Input,
  InputNumber,
  message,
  Modal,
  Popconfirm,
  Space,
  Spin,
  Tag,
  TextArea,
  TreeSelect,
} from 'antdv-next';
import { VxeGrid } from 'vxe-table';

defineOptions({ name: 'DocumentCategory' });

const { hasAccessByCodes } = useAccess();
const canAdd = hasAccessByCodes(['document:category:add']);
const canEdit = hasAccessByCodes(['document:category:edit']);
const canRemove = hasAccessByCodes(['document:category:remove']);

const rows = ref<DocumentCategory[]>([]);
const tableLoading = ref(false);
const formOpen = ref(false);
const saving = ref(false);
const editing = ref<DocumentCategory | null>(null);
const formRef = ref<FormInstance>();
const formData = ref<DocumentCategoryPayload>(emptyForm());

const flatRows = computed(() => flattenCategories(rows.value));

const columns: VxeGridProps['columns'] = [
  { type: 'seq', title: '序号', width: 60, align: 'left' },
  {
    field: 'name',
    title: '分类名称',
    treeNode: true,
    minWidth: 220,
    align: 'left',
    slots: { default: 'name' },
  },
  { field: 'code', title: '编码', width: 160 },
  {
    field: 'color',
    title: '颜色',
    width: 100,
    slots: { default: 'color' },
    resizable: false,
  },
  { field: 'icon', title: '图标', width: 120 },
  { field: 'sort', title: '排序', width: 80, resizable: false },
  {
    field: 'description',
    title: '描述',
    minWidth: 200,
    slots: { default: 'description' },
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

const gridOptions = withDefaultVxeGridOptions<DocumentCategory>({
  columns,
  height: 'auto',
  keepSource: true,
  pagerConfig: {
    enabled: false,
  },
  proxyConfig: {
    showLoading: false,
    ajax: {
      query: async () => {
        tableLoading.value = true;
        try {
          rows.value = buildCategoryTree((await documentCategoryTree()) ?? []);
          return { rows: rows.value };
        } finally {
          tableLoading.value = false;
        }
      },
      querySuccess: () => {
        nextTick(() => tableRef.value?.setAllTreeExpand(true));
      },
    },
  },
  rowConfig: {
    keyField: 'id',
  },
  scrollY: {
    enabled: false,
    gt: 0,
  },
  treeConfig: {
    parentField: 'parentId',
    rowField: 'id',
    transform: true,
  },
  toolbarConfig: {
    slots: {
      buttons: 'toolbar-left',
      tools: 'toolbar-right',
    },
  },
  id: 'document-category-index',
});

const tableRef = useTemplateRef<VxeGridInstance<DocumentCategory>>('tableRef');
const { query } = useTableQuery(ref(), tableRef);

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
    await query();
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
    await query();
  } catch (caught) {
    message.error(errorMessage(caught, '分类删除失败'));
  }
}

function expandAll() {
  tableRef.value?.setAllTreeExpand(true);
}

function collapseAll() {
  tableRef.value?.setAllTreeExpand(false);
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
      <div class="bg-card flex h-full flex-col overflow-hidden rounded-lg">
        <VxeGrid ref="tableRef" class="pt-0 pb-2" v-bind="gridOptions">
          <template #toolbar-left>
            <div class="text-[16px] font-medium">文档分类</div>
            <div class="ml-2 text-[13px] text-[#999]">
              内置分类只读；自定义分类最多 8 层，有子分类或文档时不可删除
            </div>
          </template>
          <template #toolbar-right>
            <Space>
              <Button @click="collapseAll">全部折叠</Button>
              <Button @click="expandAll">全部展开</Button>
              <Button v-if="canAdd" type="primary" @click="handleAdd()">
                新增分类
              </Button>
            </Space>
          </template>
          <template #name="{ row }">
            <div class="flex items-center gap-2">
              <span class="font-medium">{{ row.name }}</span>
              <Tag v-if="row.isSystem" color="blue">内置</Tag>
            </div>
          </template>
          <template #color="{ row }">
            <span class="inline-flex items-center gap-2">
              <span
                class="inline-block size-4 rounded border"
                :style="{ backgroundColor: row.color || 'transparent' }"
              />
              {{ row.color || '-' }}
            </span>
          </template>
          <template #description="{ row }">
            <span class="text-muted-foreground text-xs">
              {{ row.description || '-' }}
            </span>
          </template>
          <template #updateTime="{ row }">
            {{ formatTime(row.updateTime) }}
          </template>
          <template #action="{ row }">
            <Space size="small">
              <Button
                v-if="canAdd"
                size="small"
                type="link"
                @click="handleAdd(row)"
              >
                新增子分类
              </Button>
              <Button
                v-if="canEdit && !row.isSystem"
                size="small"
                type="link"
                @click="handleEdit(row)"
              >
                编辑
              </Button>
              <Popconfirm
                v-if="canRemove && !row.isSystem"
                title="确认删除该分类？有子分类或文档时后端将拒绝删除。"
                @confirm="handleRemove(row)"
              >
                <Button danger size="small" type="link">删除</Button>
              </Popconfirm>
              <span v-if="row.isSystem" class="text-muted-foreground text-xs">
                只读
              </span>
            </Space>
          </template>
          <template #loading>
            <Spin :spinning="true" size="large" />
          </template>
        </VxeGrid>
      </div>
    </Spin>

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
          <Input v-model:value="formData.name" allow-clear :maxlength="100" />
        </FormItem>
        <FormItem label="分类编码" name="code">
          <Input v-model:value="formData.code" allow-clear :maxlength="64" />
        </FormItem>
        <div class="grid grid-cols-1 gap-0 sm:grid-cols-2">
          <FormItem label="图标" name="icon">
            <Input
              v-model:value="formData.icon"
              allow-clear
              :maxlength="64"
              placeholder="如 lucide:folder"
            />
          </FormItem>
          <FormItem label="颜色" name="color">
            <ColorPicker v-model:value="formData.color" />
          </FormItem>
        </div>
        <FormItem label="排序" name="sort">
          <InputNumber v-model:value="formData.sort" class="w-full" :min="0" />
        </FormItem>
        <FormItem label="描述" name="description">
          <TextArea
            v-model:value="formData.description"
            allow-clear
            :maxlength="500"
            :rows="3"
          />
        </FormItem>
      </Form>
    </Modal>
  </Page>
</template>
