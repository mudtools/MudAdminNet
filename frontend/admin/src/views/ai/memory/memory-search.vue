<script setup lang="ts">
import type { SearchField, SearchFormInstance } from '@/components/table';

import { computed, useTemplateRef } from 'vue';

import { SearchForm } from '@/components/table';
import { getDictOptions } from '@/utils/dict';
import { DictEnum } from '@mud/foundation';

const emit = defineEmits<{
  reset: [];
  submit: [record: Record<string, any>];
}>();

/** 类型筛选取字典；状态三态为派生态，仍用 i18n 键由 SearchForm 翻译。 */
const fields = computed<SearchField[]>(() => [
  {
    allowClear: true,
    alwaysVisible: true,
    label: 'pages.ai.memory.typeLabel',
    name: 'memoryType',
    options: getDictOptions(DictEnum.AI_MEMORY_TYPE),
    type: 'select',
  },
  {
    allowClear: true,
    alwaysVisible: true,
    label: 'pages.ai.memory.columnStatus',
    name: 'status',
    options: [
      { label: 'pages.ai.memory.statusActive', value: 'active' },
      { label: 'pages.ai.memory.statusExpired', value: 'expired' },
      { label: 'pages.ai.memory.statusDisabled', value: 'disabled' },
    ],
    type: 'select',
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
    :keyword="{ placeholder: 'pages.ai.memory.keywordPlaceholder' }"
    @reset="emit('reset')"
    @submit="emit('submit', $event)"
  >
    <template #toolbar>
      <slot name="toolbar"></slot>
    </template>
  </SearchForm>
</template>
