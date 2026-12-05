<script setup lang="ts">
import type { SearchField, SearchFormInstance } from '@/components/table';

import { useTemplateRef } from 'vue';

import { SearchForm } from '@/components/table';
import { DictEnum } from '@mud/foundation';

const emit = defineEmits<{
  reset: [];
  submit: [record: Record<string, any>];
}>();

const fields: SearchField[] = [
  // 编码/名称已由关键词覆盖
  {
    label: 'pages.system.billRule.category',
    name: 'category',
    type: 'select',
    dict: DictEnum.BILL_RULE_CATEGORY,
  },
  {
    label: 'pages.common.status',
    name: 'status',
    type: 'select',
    dict: DictEnum.SYS_NORMAL_DISABLE,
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
    @reset="emit('reset')"
    @submit="emit('submit', $event)"
  >
    <template #toolbar>
      <slot name="toolbar"></slot>
    </template>
  </SearchForm>
</template>
