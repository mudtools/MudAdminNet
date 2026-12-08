<script setup lang="ts">
import type { SearchField, SearchFormInstance } from '@/components/table';

import { useTemplateRef } from 'vue';

import { useAccess } from '@/components/access';
import DocumentPickerField from '@/components/document-select/document-picker-field.vue';
import { SearchForm } from '@/components/table';
import UserPickerField from '@/components/user-select/user-picker-field.vue';

const emit = defineEmits<{
  reset: [];
  submit: [record: Record<string, any>];
}>();

const { hasAccessByCodes } = useAccess();
/** 选择器依赖文档/用户列表接口，无权限的角色降级为 ID 精确输入 */
const canSelectDocument = hasAccessByCodes(['document:list']);
const canSelectUser = hasAccessByCodes(['system:user:list']);

const fields: SearchField[] = [
  canSelectDocument
    ? {
        alwaysVisible: true,
        label: 'pages.document.accessLog.document',
        name: 'documentId',
        type: 'slot',
      }
    : {
        alwaysVisible: true,
        label: 'pages.document.accessLog.documentId',
        name: 'documentId',
        placeholder: 'pages.document.accessLog.exactMatch',
        type: 'input',
      },
  canSelectUser
    ? {
        alwaysVisible: true,
        label: 'pages.document.accessLog.operator',
        name: 'userId',
        type: 'slot',
      }
    : {
        alwaysVisible: true,
        label: 'pages.document.accessLog.userId',
        name: 'userId',
        placeholder: 'pages.document.accessLog.exactMatch',
        type: 'input',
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
  // 已删除文档 / 停用用户无法在选择器中找到，保留精确 ID 兜底
  ...(canSelectDocument
    ? [
        {
          label: 'pages.document.accessLog.documentId',
          name: 'documentIdExact',
          placeholder: 'pages.document.accessLog.exactMatch',
          type: 'input' as const,
        },
      ]
    : []),
  ...(canSelectUser
    ? [
        {
          label: 'pages.document.accessLog.userId',
          name: 'userIdExact',
          placeholder: 'pages.document.accessLog.exactMatch',
          type: 'input' as const,
        },
      ]
    : []),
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
      <DocumentPickerField
        v-if="canSelectDocument"
        v-model:value="model.documentId"
        :modal-title="$t('pages.document.accessLog.documentPickerTitle')"
      />
    </template>
    <template #field-userId="{ model }">
      <UserPickerField
        v-if="canSelectUser"
        v-model:value="model.userId"
        default-status=""
        :modal-title="$t('pages.document.accessLog.operatorPickerTitle')"
      />
    </template>
    <template #toolbar>
      <slot name="toolbar"></slot>
    </template>
  </SearchForm>
</template>
