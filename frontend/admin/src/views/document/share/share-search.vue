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
    label: 'pages.document.share.shareCode',
    name: 'shareCode',
    type: 'input',
    alwaysVisible: true,
    placeholder: 'pages.document.share.shareCodePlaceholder',
  },
  {
    label: 'pages.document.share.category',
    name: 'categoryId',
    type: 'slot',
    defaultValue: 'ALL',
  },
  {
    label: 'pages.common.status',
    name: 'status',
    type: 'select',
    options: [
      { label: 'pages.document.share.statusActive', value: 'Active' },
      { label: 'pages.document.share.statusCancelled', value: 'Cancelled' },
      { label: 'pages.document.share.statusExpired', value: 'Expired' },
      {
        label: 'pages.document.share.statusLimitReached',
        value: 'LimitReached',
      },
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
    :keyword="{
      label: 'pages.document.share.documentName',
      name: 'documentName',
      placeholder: 'pages.document.share.documentNamePlaceholder',
    }"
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
