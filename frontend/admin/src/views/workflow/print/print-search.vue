<script setup lang="ts">
import type { SearchField, SearchFormInstance } from '@/components/table';

import { onMounted, ref, useTemplateRef } from 'vue';

import { flowFormList } from '@/api/workflow/form';
import { SearchForm } from '@/components/table';

import { enabledOptions } from './data';

const emit = defineEmits<{
  reset: [];
  submit: [record: Record<string, any>];
}>();

// 模板名称已由关键词覆盖
const fields = ref<SearchField[]>([
  {
    label: 'pages.workflow.print.form',
    name: 'formId',
    type: 'select',
    options: [],
  },
  {
    label: 'pages.common.status',
    name: 'enabled',
    type: 'select',
    options: enabledOptions,
  },
]);

const formRef = useTemplateRef<SearchFormInstance>('formRef');

onMounted(async () => {
  const result = await flowFormList({ pageNum: 1, pageSize: 500 });
  fields.value[0]!.options = (result.rows ?? []).map((item) => ({
    label: item.formName
      ? `${item.formName}${item.formCode ? ` (${item.formCode})` : ''}`
      : String(item.id),
    value: String(item.id),
  }));
});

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
