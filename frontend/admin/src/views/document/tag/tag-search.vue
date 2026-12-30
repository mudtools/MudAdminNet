<script setup lang="ts">
import type { SearchField, SearchFormInstance } from '@/components/table';
import type { DocumentSearchValues } from '@/views/document/shared';

import { useTemplateRef } from 'vue';

import { SearchForm } from '@/components/table';

const emit = defineEmits<{
  reset: [];
  submit: [record: DocumentSearchValues];
}>();

const fields: SearchField[] = [];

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
      label: 'pages.document.tag.name',
      placeholder: 'pages.document.tag.keywordPlaceholder',
    }"
    @reset="emit('reset')"
    @submit="emit('submit', $event)"
  >
    <template #toolbar>
      <slot name="toolbar"></slot>
    </template>
  </SearchForm>
</template>
