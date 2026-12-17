<script setup lang="ts">
import type { SearchField, SearchFormInstance } from '@/components/table';

import { useTemplateRef } from 'vue';

import {
  createDocumentSelectorSource,
  createUserSelectorSource,
  documentSelectorColumns,
  documentStatusOptions,
  userSelectorColumns,
  userSelectorLabels,
  userStatusOptions,
} from '@/components/selectors';
import { SearchForm } from '@/components/table';
import { SelectorField } from '@mud/ui/business/selector';
import { useI18n } from '@mud/ui/locales';

const emit = defineEmits<{
  reset: [];
  submit: [record: Record<string, any>];
}>();

const { t } = useI18n() as unknown as {
  t: (key: string, args?: Record<string, unknown>) => string;
};

/**
 * 选择器自带权限降级：无 `document:list` / `system:user:list` 的角色会退化为 ID 输入，
 * 页面不再做权限分支（已删除文档、停用用户直接输 ID 也能查）。
 */
const documentSource = createDocumentSelectorSource();
/** 日志筛选需要能查到已停用账号，仅展示状态不置灰 */
const userSource = createUserSelectorSource({ disableInactive: false });

const fields: SearchField[] = [
  {
    alwaysVisible: true,
    label: 'pages.document.accessLog.document',
    name: 'documentId',
    type: 'slot',
  },
  {
    alwaysVisible: true,
    label: 'pages.document.accessLog.operator',
    name: 'userId',
    type: 'slot',
  },
  {
    label: 'pages.document.accessLog.action',
    name: 'action',
    options: [
      { label: 'pages.document.accessLog.actionPreview', value: 'Preview' },
      { label: 'pages.document.accessLog.actionDownload', value: 'Download' },
      {
        label: 'pages.document.accessLog.actionSharePreview',
        value: 'SharePreview',
      },
      {
        label: 'pages.document.accessLog.actionShareDownload',
        value: 'ShareDownload',
      },
    ],
    type: 'select',
  },
  {
    label: 'pages.document.accessLog.timeRange',
    name: 'range',
    type: 'dateRange',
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
    :keyword="false"
    @reset="emit('reset')"
    @submit="emit('submit', $event)"
  >
    <template #field-documentId="{ model }">
      <SelectorField
        v-model="model.documentId"
        :columns="documentSelectorColumns(t)"
        :placeholder="$t('pages.document.accessLog.exactMatch')"
        :source="documentSource"
        :status-options="documentStatusOptions(t)"
        :title="$t('pages.document.accessLog.documentPickerTitle')"
      />
    </template>
    <template #field-userId="{ model }">
      <SelectorField
        v-model="model.userId"
        :columns="userSelectorColumns(t)"
        :labels="userSelectorLabels(t)"
        :placeholder="$t('pages.document.accessLog.exactMatch')"
        :source="userSource"
        :status-options="userStatusOptions(t)"
        :title="$t('pages.document.accessLog.operatorPickerTitle')"
      />
    </template>
    <template #toolbar>
      <slot name="toolbar"></slot>
    </template>
  </SearchForm>
</template>
