<script setup lang="ts">
import type { DocumentCategory } from '@/api/document/model';
import type { SearchField, SearchFormInstance } from '@/components/table';

import { useTemplateRef } from 'vue';

import { SearchForm } from '@/components/table';
import DocumentCategorySelect from '@/views/document/components/document-category-select.vue';
import { Select } from 'antdv-next';

defineProps<{
  categories: DocumentCategory[];
  tagOptions: { label: string; value: string }[];
}>();

const emit = defineEmits<{
  reset: [];
  submit: [record: Record<string, any>];
}>();

const fields: SearchField[] = [
  {
    label: '分类',
    name: 'categoryId',
    type: 'slot',
    defaultValue: 'ALL',
    alwaysVisible: true,
  },
  {
    label: '标签',
    name: 'tagIds',
    type: 'slot',
    defaultValue: [],
  },
  {
    label: '状态',
    name: 'status',
    type: 'select',
    options: [
      { label: '草稿', value: 'Draft' },
      { label: '已发布', value: 'Published' },
      { label: '已归档', value: 'Archived' },
    ],
  },
];

const formRef = useTemplateRef<SearchFormInstance>('formRef');

function getValues() {
  return formRef.value?.getValues() ?? {};
}

function resetFields() {
  formRef.value?.resetFields();
}

defineExpose({ getValues, resetFields });
</script>

<template>
  <SearchForm
    ref="formRef"
    :fields="fields"
    :keyword="{ placeholder: '文档名称或编号' }"
    @reset="emit('reset')"
    @submit="emit('submit', $event)"
  >
    <template #field-categoryId="{ model }">
      <DocumentCategorySelect
        v-model:value="model.categoryId"
        :categories="categories"
        mode="filter"
      />
    </template>
    <template #field-tagIds="{ model }">
      <Select
        v-model:value="model.tagIds"
        allow-clear
        class="w-full"
        mode="multiple"
        :options="tagOptions"
        option-filter-prop="label"
        placeholder="全部标签"
        show-search
      />
    </template>
    <template #toolbar>
      <slot name="toolbar"></slot>
    </template>
  </SearchForm>
</template>
