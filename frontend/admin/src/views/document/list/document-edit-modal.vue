<script setup lang="ts">
import type { DocumentCategory, DocumentItem } from '@/api/document/model';
import type { FormInstance } from 'antdv-next';

import { computed, ref } from 'vue';

import { documentUpdate, documentUpload } from '@/api/document';
import { useVbenModal } from '@/components';
import {
  categorySelectOptions,
  errorMessage,
  formatFileSize,
} from '@/views/document/shared';
import { FORM_LABEL_COL } from '@mud/foundation';
import {
  Button,
  Form,
  FormItem,
  Input,
  message,
  Select,
  TreeSelect,
} from 'antdv-next';

interface DocumentEditPayload {
  categories?: DocumentCategory[];
  defaultCategoryId?: string;
  defaultTagIds?: string[];
  record?: DocumentItem | null;
  tagOptions?: { label: string; value: string }[];
}

const emit = defineEmits<{ reload: [] }>();

const editing = ref<DocumentItem | null>(null);
const categories = ref<DocumentCategory[]>([]);
const tagOptions = ref<{ label: string; value: string }[]>([]);
const selectedFile = ref<File | null>(null);
const fileInputRef = ref<HTMLInputElement>();
const formInstance = ref<FormInstance>();
const formData = ref<{ categoryId: string; name: string; tagIds: string[] }>({
  categoryId: '',
  name: '',
  tagIds: [],
});

const title = computed(() => (editing.value ? '编辑文档' : '上传文档'));
const categoryOptions = computed(() => categorySelectOptions(categories.value));

const rules = {
  categoryId: [{ required: true, message: '请选择文档分类' }],
  name: [{ required: true, message: '请输入文档名称' }],
};

const [BasicModal, modalApi] = useVbenModal({
  width: 560,
  onOpenChange(isOpen) {
    if (!isOpen) {
      return null;
    }
    const data = modalApi.getData<DocumentEditPayload>();
    categories.value = data.categories ?? [];
    tagOptions.value = data.tagOptions ?? [];
    editing.value = data.record ?? null;
    selectedFile.value = null;
    formData.value = editing.value
      ? {
          categoryId: String(editing.value.categoryId),
          name: editing.value.name,
          tagIds: [
            ...(editing.value.tagIds ??
              editing.value.tags?.map((tag) => String(tag.id)) ??
              []),
          ],
        }
      : {
          categoryId: data.defaultCategoryId || categories.value[0]?.id || '',
          name: '',
          tagIds: [...(data.defaultTagIds ?? [])],
        };
    return null;
  },
  onClosed() {
    formData.value = { categoryId: '', name: '', tagIds: [] };
    selectedFile.value = null;
    formInstance.value?.resetFields();
  },
  onConfirm: handleConfirm,
});

function handleFileChange(event: Event) {
  const input = event.target as HTMLInputElement;
  const file = input.files?.[0];
  if (!file) {
    return;
  }
  selectedFile.value = file;
  if (!formData.value.name.trim()) {
    formData.value.name = file.name.replace(/\.[^.]+$/, '');
  }
}

async function handleConfirm() {
  try {
    await formInstance.value?.validate();
  } catch {
    return;
  }
  if (!editing.value && !selectedFile.value) {
    message.error('请选择要上传的文件');
    return;
  }

  modalApi.lock(true);
  try {
    if (editing.value) {
      await documentUpdate(editing.value.id, {
        categoryId: formData.value.categoryId,
        id: editing.value.id,
        name: formData.value.name.trim(),
        tagIds: formData.value.tagIds.map(String),
        version: editing.value.version,
      });
      message.success('文档已更新');
    } else if (selectedFile.value) {
      await documentUpload({
        categoryId: formData.value.categoryId,
        file: selectedFile.value,
        name: formData.value.name.trim(),
        tagIds: formData.value.tagIds.map(String),
      });
      message.success('文档上传成功');
    }
    emit('reload');
    await modalApi.close();
  } catch (caught) {
    message.error(errorMessage(caught, '文档保存失败'));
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
      <FormItem v-if="!editing" label="文件">
        <input
          ref="fileInputRef"
          class="hidden"
          type="file"
          @change="handleFileChange"
        />
        <Button @click="fileInputRef?.click()">选择文件</Button>
        <div v-if="selectedFile" class="mt-2 text-sm">
          {{ selectedFile.name }} · {{ formatFileSize(selectedFile.size) }}
        </div>
      </FormItem>
      <FormItem label="文档名称" name="name">
        <Input v-model:value="formData.name" allow-clear :maxlength="255" />
      </FormItem>
      <FormItem label="分类" name="categoryId">
        <TreeSelect
          v-model:value="formData.categoryId"
          class="w-full"
          placeholder="请选择分类"
          :tree-data="categoryOptions"
          tree-default-expand-all
        />
      </FormItem>
      <FormItem label="标签" name="tagIds">
        <Select
          v-model:value="formData.tagIds"
          allow-clear
          class="w-full"
          mode="multiple"
          :options="tagOptions"
          option-filter-prop="label"
          placeholder="请选择标签"
          show-search
        />
      </FormItem>
    </Form>
  </BasicModal>
</template>
