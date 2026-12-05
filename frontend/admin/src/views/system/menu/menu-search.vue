<script setup lang="ts">
import type { SearchField, SearchFormInstance } from '@/components/table';
import type { MenuDomain } from '@mud/foundation';

import { computed, useTemplateRef } from 'vue';

import { SearchForm } from '@/components/table';
import { DictEnum, MENU_DOMAINS } from '@mud/foundation';

import { MENU_APP_UNASSIGNED } from './data';

const props = defineProps<{
  /** 业务应用下拉选项：由页面统一加载，避免搜索区与列表各拉一次 */
  appOptions: { label: string; value: string }[];
  /** 当前页签所属域：域由页签表达，搜索区不再重复提供该筛选 */
  domain: MenuDomain;
}>();

const emit = defineEmits<{
  reset: [];
  submit: [record: Record<string, any>];
}>();

/** 两域通用筛选（关键词由 SearchForm 首行承担） */
const commonFields: SearchField[] = [
  {
    label: 'pages.system.menu.status',
    name: 'status',
    type: 'select',
    dict: DictEnum.SYS_NORMAL_DISABLE,
  },
  {
    label: 'pages.system.menu.visibleStatus',
    name: 'visible',
    type: 'select',
    dict: DictEnum.SYS_SHOW_HIDE,
  },
];

/** 业务域专有筛选：应用归属（含未归属）与 APP 入口，仅业务端页签有意义 */
const bizFields = computed<SearchField[]>(() => [
  {
    label: 'pages.system.menu.businessApp',
    name: 'businessAppId',
    type: 'select',
    options: [
      ...props.appOptions,
      { label: 'pages.system.menu.genericMenu', value: MENU_APP_UNASSIGNED },
    ],
  },
  {
    label: 'pages.system.menu.appEntry',
    name: 'mobile',
    type: 'select',
    // 用字符串取值：Select 的 option value 保持简单标量，避免布尔值参与比较
    options: [
      { label: 'pages.system.menu.appOnly', value: 'true' },
      { label: 'pages.system.menu.appExclude', value: 'false' },
    ],
  },
]);

const fields = computed<SearchField[]>(() =>
  props.domain === MENU_DOMAINS.biz
    ? [...bizFields.value, ...commonFields]
    : commonFields,
);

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
