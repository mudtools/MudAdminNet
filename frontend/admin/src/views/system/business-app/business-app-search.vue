<script setup lang="ts">
import type { SearchField, SearchFormInstance } from '@/components/table';

import { useTemplateRef } from 'vue';

import { SearchForm } from '@/components/table';

import { statusOptions } from './data';

import { AI_MODEL_TYPE_OPTIONS } from './model';

const emit = defineEmits<{
  reset: [];
  submit: [record: Record<string, any>];
}>();

const fields: SearchField[] = [
<<<<<<<< HEAD:frontend/admin/src/views/system/business-app/business-app-search.vue
  { label: '应用名称', name: 'name', type: 'input' },
  { label: '状态', name: 'status', type: 'select', options: statusOptions },
========
  {
    label: '模型类型',
    name: 'modelType',
    type: 'select',
    options: AI_MODEL_TYPE_OPTIONS,
  },
  // 模型标识/展示名已由关键词覆盖
  {
    label: '状态',
    name: 'status',
    type: 'select',
    dict: DictEnum.SYS_NORMAL_DISABLE,
  },
>>>>>>>> origin/master:frontend/admin/src/views/ai/model/ai-model-search.vue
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
    @reset="emit('reset')"
    @submit="emit('submit', $event)"
  >
    <template #toolbar>
      <slot name="toolbar"></slot>
    </template>
  </SearchForm>
</template>
