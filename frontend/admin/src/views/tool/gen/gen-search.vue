<script setup lang="ts">
import type { SearchField, SearchFormInstance } from '@/components/table';

import { computed, useTemplateRef } from 'vue';

import { SearchForm } from '@/components/table';

const props = defineProps<{
  dataSourceOptions?: SelectOption[];
}>();

const emit = defineEmits<{
  reset: [];
  submit: [record: Record<string, any>];
}>();

interface SelectOption {
  label: string;
  value: string;
}

const fields = computed<SearchField[]>(() => [
  {
    label: '数据源',
    name: 'dataName',
    type: 'select',
    options: props.dataSourceOptions ?? [],
    allowClear: false,
  },
  { label: '表名称', name: 'tableName' },
  { label: '表描述', name: 'tableComment' },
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
    @reset="emit('reset')"
    @submit="emit('submit', $event)"
  >
    <template #toolbar>
      <slot name="toolbar"></slot>
    </template>
  </SearchForm>
</template>
