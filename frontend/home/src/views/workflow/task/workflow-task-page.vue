<script setup lang="ts">
import type { SearchField } from '@mud/ui/business';

import type { Component } from 'vue';

import type { BusinessFormTarget } from './business-form';

import { useRouter } from 'vue-router';

import { Page, SearchForm } from '@mud/ui/business';
import { useWorkflowContext } from '@mud/workflow/provider';
import { LeaveDescription, WorkflowReadonlyForm } from '@mud/workflow/views';
import { message } from 'antdv-next';

import { normalizeBusinessFormPath, openBusinessForm } from './business-form';

defineOptions({ name: 'WorkflowTaskPage' });

withDefaults(
  defineProps<{
    description?: string;
    icon?: string;
    title?: string;
    view: Component;
  }>(),
  { title: '任务' },
);

const router = useRouter();
const { hasAccess } = useWorkflowContext();
const businessForms: Record<string, Component> = {
  '/workflow/leave': LeaveDescription,
};
const fields: SearchField[] = [
  { label: '流程名称', name: 'flowName' },
  { label: '当前节点', name: 'nodeName' },
  { label: '流程编码', name: 'flowCode' },
  { label: '分类', name: 'category' },
];

function registeredBusinessForm(formPath: string) {
  const path = normalizeBusinessFormPath(formPath);
  if (path === '/workflow/leave' && !hasAccess(['workflow:leave:query'])) {
    return undefined;
  }
  return path ? businessForms[path] : undefined;
}

async function handleOpenBusiness(target: BusinessFormTarget) {
  try {
    if (await openBusinessForm(router, target)) {
      return;
    }
  } catch (cause) {
    console.error(cause);
  }
  message.error('业务表单页面不存在或打开失败，请联系管理员。');
}

function handleSubmit(
  values: Record<string, any>,
  draft: Record<string, any>,
  search: () => void,
) {
  Object.assign(draft, {
    category: values.category ?? '',
    flowCode: values.flowCode ?? '',
    flowName: values.flowName ?? '',
    nodeName: values.nodeName ?? '',
  });
  search();
}
</script>

<template>
  <Page :description="description" :icon="icon" :title="title">
    <component :is="view" @open-business="handleOpenBusiness">
      <template #filters="{ draft, reset, search }">
        <SearchForm
          :fields="fields"
          :keyword="false"
          @reset="reset"
          @submit="handleSubmit($event, draft, search)"
        />
      </template>
      <template #form="{ projection }">
        <component
          v-if="registeredBusinessForm(projection.businessRoute)"
          :is="registeredBusinessForm(projection.businessRoute)"
          :business-id="projection.item.businessId"
        />
        <WorkflowReadonlyForm v-else :projection="projection.form" />
      </template>
    </component>
  </Page>
</template>
