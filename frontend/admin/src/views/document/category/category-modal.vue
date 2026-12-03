<script setup lang="ts">
import type {
  DocumentCategory,
  DocumentCategoryPayload,
  DocumentCategoryUpdatePayload,
} from '@/api/document/model';
import type { FormInstance } from 'antdv-next';

import { computed, ref } from 'vue';

import { documentCategoryCreate, documentCategoryUpdate } from '@/api/document';
import { useVbenModal } from '@/components';
import { errorMessage, flattenCategories } from '@/views/document/shared';
import { FORM_LABEL_COL } from '@mud/foundation';
import {
  ColorPicker,
  Form,
  FormItem,
  Input,
  InputNumber,
  message,
  TextArea,
  TreeSelect,
} from 'antdv-next';

interface DocumentCategoryPayloadData {
  categories?: DocumentCategory[];
  parentId?: string;
  record?: DocumentCategory | null;
}

const emit = defineEmits<{ reload: [] }>();

const editing = ref<DocumentCategory | null>(null);
const categories = ref<DocumentCategory[]>([]);
const flatCategories = ref<DocumentCategory[]>([]);
const formInstance = ref<FormInstance>();
const formData = ref<DocumentCategoryPayload>(emptyForm());

const title = computed(() => (editing.value ? '编辑分类' : '新增分类'));

const rules = {
  code: [
    { required: true, message: '请输入分类编码' },
    {
      pattern: /^[A-Za-z0-9_-]+$/,
      message: '分类编码仅支持字母、数字、下划线和连字符',
    },
    { max: 64, message: '分类编码不能超过 64 个字符' },
  ],
  name: [
    { required: true, message: '请输入分类名称' },
    { max: 100, message: '分类名称不能超过 100 个字符' },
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
  return [
    { label: '顶级分类', value: '0' },
    ...withoutBranch(categories.value),
  ];
});

const [BasicModal, modalApi] = useVbenModal({
  width: 620,
  onOpenChange(isOpen) {
    if (!isOpen) {
      return null;
    }
    const data = modalApi.getData<DocumentCategoryPayloadData>();
    categories.value = data.categories ?? [];
    flatCategories.value = flattenCategories(categories.value);
    editing.value = data.record ?? null;
    formData.value = editing.value
      ? {
          code: editing.value.code,
          color: editing.value.color || '#1677ff',
          description: editing.value.description ?? null,
          icon: editing.value.icon ?? null,
          name: editing.value.name,
          parentId: String(editing.value.parentId || '0'),
          sort: editing.value.sort,
        }
      : {
          ...emptyForm(),
          parentId: data.parentId ?? '0',
        };
    return null;
  },
  onClosed() {
    formData.value = emptyForm();
    formInstance.value?.resetFields();
  },
  onConfirm: handleConfirm,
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

function categoryDepth(parentId: string): number {
  const byId = new Map(
    flatCategories.value.map((item) => [String(item.id), item]),
  );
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

async function handleConfirm() {
  try {
    await formInstance.value?.validate();
  } catch {
    return;
  }
  if (categoryDepth(formData.value.parentId) + 1 > 8) {
    message.error('分类最大支持 8 层');
    return;
  }

  modalApi.lock(true);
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
    emit('reload');
    await modalApi.close();
  } catch (caught) {
    message.error(errorMessage(caught, '分类保存失败'));
  } finally {
    modalApi.lock(false);
  }
}
</script>

<template>
  <BasicModal :title="title">
    <Form
      ref="formInstance"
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
  </BasicModal>
</template>
