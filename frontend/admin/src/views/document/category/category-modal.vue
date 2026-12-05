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
import {
  categorySelectOptions,
  errorMessage,
  excludeCategorySubtree,
  flattenCategories,
} from '@/views/document/shared';
import { FORM_LABEL_COL } from '@mud/foundation';
import { IconPicker } from '@mud/ui/business/icon-picker';
import { useI18n } from '@mud/ui/locales';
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

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

const editing = ref<DocumentCategory | null>(null);
const categories = ref<DocumentCategory[]>([]);
const flatCategories = ref<DocumentCategory[]>([]);
const formInstance = ref<FormInstance>();
const formData = ref<DocumentCategoryPayload>(emptyForm());

const title = computed(() =>
  editing.value
    ? t('pages.document.category.editCategory')
    : t('pages.document.category.addCategory'),
);

const rules = {
  code: [
    { required: true, message: t('pages.document.category.codeRequired') },
    {
      pattern: /^[A-Za-z0-9_-]+$/,
      message: t('pages.document.category.codePattern'),
    },
    { max: 64, message: t('pages.document.category.codeMax') },
  ],
  name: [
    { required: true, message: t('pages.document.category.nameRequired') },
    { max: 100, message: t('pages.document.category.nameMax') },
  ],
  sort: [
    { required: true, message: t('pages.document.category.sortRequired') },
  ],
};

const parentTreeData = computed(() => [
  { label: t('pages.document.category.topLevel'), value: '0' },
  ...categorySelectOptions(
    excludeCategorySubtree(categories.value, editing.value?.id),
  ),
]);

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
    message.error(t('pages.document.category.maxDepth'));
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
    message.success(t('pages.document.category.saveSuccess'));
    emit('reload');
    await modalApi.close();
  } catch (caught) {
    message.error(
      errorMessage(caught, t('pages.document.category.saveFailed')),
    );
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
      <FormItem :label="$t('pages.document.category.parent')" name="parentId">
        <TreeSelect
          v-model:value="formData.parentId"
          class="w-full"
          :tree-data="parentTreeData"
          tree-default-expand-all
        />
      </FormItem>
      <FormItem :label="$t('pages.document.category.name')" name="name">
        <Input v-model:value="formData.name" allow-clear :maxlength="100" />
      </FormItem>
      <FormItem :label="$t('pages.document.category.code')" name="code">
        <Input v-model:value="formData.code" allow-clear :maxlength="64" />
      </FormItem>
      <div class="grid grid-cols-1 gap-0 sm:grid-cols-2">
        <FormItem :label="$t('pages.document.category.icon')" name="icon">
          <IconPicker
            v-model="formData.icon"
            :placeholder="$t('pages.document.category.iconPlaceholder')"
          />
        </FormItem>
        <FormItem :label="$t('pages.document.category.color')" name="color">
          <ColorPicker v-model:value="formData.color" />
        </FormItem>
      </div>
      <FormItem :label="$t('pages.document.category.sort')" name="sort">
        <InputNumber v-model:value="formData.sort" class="w-full" :min="0" />
      </FormItem>
      <FormItem
        :label="$t('pages.document.category.description')"
        name="description"
      >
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
