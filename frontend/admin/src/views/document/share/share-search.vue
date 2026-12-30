<script setup lang="ts">
import type { DocumentCategory } from '@/api/document/model';
import type { SearchField, SearchFormInstance } from '@/components/table';
import type { DocumentSearchValues } from '@/views/document/shared';

import { computed, useTemplateRef } from 'vue';

import { SearchForm } from '@/components/table';
import DocumentCategorySelect from '@/views/document/components/document-category-select.vue';
import { SHARE_STATUSES, shareStatusLabel } from '@/views/document/shared';

defineProps<{
  categories: DocumentCategory[];
}>();

const emit = defineEmits<{
  reset: [];
  submit: [record: DocumentSearchValues];
}>();

// 分享状态筛选项与列表展示同源：取值由布尔字段推导，文案统一走 i18n
const statusOptions = computed(() =>
  SHARE_STATUSES.map((value) => ({
    label: shareStatusLabel(value),
    value,
  })),
);

const fields = computed<SearchField[]>(() => [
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
    options: statusOptions.value,
  },
]);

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
