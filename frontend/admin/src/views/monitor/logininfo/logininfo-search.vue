<script setup lang="ts">
import type { SearchField, SearchFormInstance } from '@/components/table';

import { useTemplateRef } from 'vue';

import { SearchForm } from '@/components/table';
import { CLIENT_PLATFORM_OPTIONS } from '@/utils/client-platform';
import { DictEnum } from '@mud/foundation';

const emit = defineEmits<{
  reset: [];
  submit: [record: Record<string, any>];
}>();

const fields: SearchField[] = [
  {
    label: 'pages.monitor.logininfo.platform',
    name: 'clientKey',
    type: 'select',
    options: CLIENT_PLATFORM_OPTIONS,
  },
  {
    label: 'pages.monitor.logininfo.deviceType',
    name: 'deviceType',
    type: 'select',
    dict: DictEnum.SYS_DEVICE_TYPE,
  },
  // 账号/IP/登录地点已由关键词覆盖
  {
    label: 'pages.monitor.logininfo.status',
    name: 'status',
    type: 'select',
    dict: DictEnum.SYS_COMMON_STATUS,
  },
  {
    label: 'pages.monitor.logininfo.loginDate',
    name: 'dateTime',
    type: 'dateRange',
    transform: 'dayRange',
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
