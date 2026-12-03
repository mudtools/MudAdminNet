<script setup lang="ts">
import type { SearchField, SearchFormInstance } from '@/components/table';
import type { CategorySelectOption } from '@/views/document/shared';

import { useTemplateRef } from 'vue';

import { SearchForm } from '@/components/table';
import { TreeSelect } from 'antdv-next';

defineProps<{
  categoryOptions: CategorySelectOption[];
}>();

const emit = defineEmits<{
  reset: [];
  submit: [record: Record<string, any>];
}>();

const fields: SearchField[] = [
  {
    label: '分享码',
    name: 'shareCode',
    type: 'input',
    alwaysVisible: true,
    placeholder: '请输入分享码',
  },
  {
    label: '分类',
    name: 'categoryId',
    type: 'slot',
    defaultValue: 'ALL',
  },
  {
    label: '状态',
    name: 'status',
    type: 'select',
    options: [
      { label: '有效', value: 'Active' },
      { label: '已取消', value: 'Cancelled' },
      { label: '已过期', value: 'Expired' },
      { label: '已达上限', value: 'LimitReached' },
    ],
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
    :keyword="{
      label: '文档名称',
      name: 'documentName',
      placeholder: '请输入文档名称',
    }"
    @reset="emit('reset')"
    @submit="emit('submit', $event)"
  >
    <template #field-categoryId="{ model }">
      <TreeSelect
        v-model:value="model.categoryId"
        class="w-full"
        :tree-data="[{ label: '全部分类', value: 'ALL' }, ...categoryOptions]"
        tree-default-expand-all
      />
    </template>
    <template #toolbar>
      <slot name="toolbar"></slot>
    </template>
  </SearchForm>
</template>
