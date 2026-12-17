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

/** 启停筛选复用 sys_normal_disable（0 正常 / 1 停用） */
const fields = computed<SearchField[]>(() => [
  {
    alwaysVisible: true,
    label: 'pages.common.status',
    name: 'status',
    options: getDictOptions(DictEnum.SYS_NORMAL_DISABLE),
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
    :keyword="{
      label: 'pages.ai.mcpServer.nameLabel',
      name: 'name',
      placeholder: 'pages.ai.mcpServer.nameSearchPlaceholder',
    }"
    @reset="emit('reset')"
    @submit="emit('submit', $event)"
  >
    <template #toolbar>
      <slot name="toolbar"></slot>
    </template>
  </SearchForm>
</template>
