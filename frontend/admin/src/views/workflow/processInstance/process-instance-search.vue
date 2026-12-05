<script setup lang="ts">
import type { SearchField, SearchFormInstance } from '@/components/table';

import { computed, onMounted, ref, useTemplateRef } from 'vue';

import { instanceFormOptions } from '@/api/workflow/instance';
import { SearchForm } from '@/components/table';

const emit = defineEmits<{
  reset: [];
  submit: [record: Record<string, any>];
}>();

/** 表单筛选项来自后端（定义级在线表单去重），与实例列表「表单」列同口径 */
const formOptions = ref<{ label: string; value: string }[]>([]);

const fields = computed<SearchField[]>(() => [
  // 流程名称/编码已由关键词覆盖，任务名称保留（关键词不含节点名）
  {
    label: 'pages.workflow.processInstance.searchNodeName',
    name: 'nodeName',
  },
  {
    label: 'pages.workflow.processInstance.searchForm',
    name: 'formPath',
    options: formOptions.value,
    placeholder: 'pages.workflow.processInstance.searchFormPlaceholder',
    type: 'select',
  },
]);

onMounted(async () => {
  try {
    const options = await instanceFormOptions();
    formOptions.value = (options ?? [])
      .filter((option) => option.formPath)
      .map((option) => ({
        label: option.formName || option.formPath,
        value: option.formPath,
      }));
  } catch (error) {
    // 选项加载失败不阻断查询，表单筛选留空即可
    console.error(error);
  }
});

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
