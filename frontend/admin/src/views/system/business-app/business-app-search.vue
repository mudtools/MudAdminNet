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

/** 状态取值来自后端 SysBusinessAppStatuses，筛选项统一走字典 */
const fields = computed<SearchField[]>(() => [
  { label: 'pages.system.businessApp.name', name: 'name', type: 'input' },
  { label: 'pages.system.businessApp.code', name: 'code', type: 'input' },
  {
    label: 'pages.common.status',
    name: 'status',
    type: 'select',
    options: getDictOptions(DictEnum.SYS_BUSINESS_APP_STATUS),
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
    @reset="emit('reset')"
    @submit="emit('submit', $event)"
  >
    <template #toolbar>
      <slot name="toolbar"></slot>
    </template>
  </SearchForm>
</template>
