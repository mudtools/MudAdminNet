<script setup lang="ts">
import type { SearchField, SearchFormInstance } from '@/components/table';
import type { CategorySelectOption } from '@/views/document/shared';

import { useTemplateRef } from 'vue';

import { SearchForm } from '@/components/table';
import { Select, TreeSelect } from 'antdv-next';

defineProps<{
  categoryOptions: CategorySelectOption[];
  tagOptions: { label: string; value: string }[];
}>();

const emit = defineEmits<{
  reset: [];
  submit: [record: Record<string, any>];
}>();

const fields: SearchField[] = [
  {
    label: '分类',
    name: 'categoryId',
    type: 'slot',
    defaultValue: 'ALL',
    alwaysVisible: true,
  },
  {
    label: '标签',
    name: 'tagIds',
    type: 'slot',
    defaultValue: [],
  },
  {
    label: '状态',
    name: 'status',
    type: 'select',
    options: [
      { label: '草稿', value: 'Draft' },
      { label: '已发布', value: 'Published' },
      { label: '已归档', value: 'Archived' },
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
    :keyword="{ placeholder: '文档名称或编号' }"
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
    <template #field-tagIds="{ model }">
      <Select
        v-model:value="model.tagIds"
        allow-clear
        class="w-full"
        mode="multiple"
        :options="tagOptions"
        option-filter-prop="label"
        placeholder="全部标签"
        show-search
      />
    </template>
    <template #toolbar>
      <slot name="toolbar"></slot>
    </template>
  </SearchForm>
</template>
