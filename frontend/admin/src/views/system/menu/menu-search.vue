<script setup lang="ts">
import type { SearchField, SearchFormInstance } from '@/components/table';

import { useTemplateRef } from 'vue';

import { SearchForm } from '@/components/table';
import { DictEnum, MENU_DOMAINS } from '@mud/foundation';

const emit = defineEmits<{
  reset: [];
  submit: [record: Record<string, any>];
}>();

const fields: SearchField[] = [
  // 菜单名称/路由/权限标识/组件已由关键词覆盖
  {
    label: '所属域',
    name: 'domain',
    type: 'select',
    options: [
      { label: '管理端', value: MENU_DOMAINS.admin },
      { label: '业务端 / APP', value: MENU_DOMAINS.biz },
    ],
  },
  {
    label: '菜单状态',
    name: 'status',
    type: 'select',
    dict: DictEnum.SYS_NORMAL_DISABLE,
  },
  {
    label: '显示状态',
    name: 'visible',
    type: 'select',
    dict: DictEnum.SYS_SHOW_HIDE,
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
