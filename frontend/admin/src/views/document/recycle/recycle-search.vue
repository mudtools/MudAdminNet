<script setup lang="ts">
import type { DocumentCategory } from '@/api/document/model';
import type { SearchField, SearchFormInstance } from '@/components/table';

import { useTemplateRef } from 'vue';

import { SearchForm } from '@/components/table';
import DocumentCategorySelect from '@/views/document/components/document-category-select.vue';

defineProps<{
  categories: DocumentCategory[];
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
    :default-expanded="true"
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
    <template #toolbar>
      <slot name="toolbar"></slot>
    </template>
  </SearchForm>
</template>
