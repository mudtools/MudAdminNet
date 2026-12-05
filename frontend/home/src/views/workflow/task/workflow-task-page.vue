<script setup lang="ts">
import type { SearchField } from '@mud/ui/business';
import type { BusinessFormTarget, WorkflowTaskPanel } from '@mud/workflow/core';

import type { Component } from 'vue';

import { computed } from 'vue';
import { useRouter } from 'vue-router';

import { $t } from '@/locales';
import { Page, SearchForm } from '@mud/ui/business';
import {
  createBusinessFormRegistry,
  normalizeBusinessFormPath,
  openBusinessForm,
} from '@mud/workflow/core';
import { useWorkflowContext } from '@mud/workflow/provider';
import { LeaveDescription, WorkflowReadonlyForm } from '@mud/workflow/views';
import { message } from 'antdv-next';

defineOptions({ name: 'WorkflowTaskPage' });

const props = defineProps<{
  description?: string;
  icon?: string;
  /**
   * 列表面板，需与视图内部 WorkflowTaskView 的 panel 一致：
   * 决定可用筛选项（「我的申请」分页接口不支持时间范围）。
   * 未指定时按不含时间范围的保守口径处理。
   */
  panel?: WorkflowTaskPanel;
  title?: string;
  view: Component;
}>();

const router = useRouter();
const { hasAccess } = useWorkflowContext();
const pageTitle = computed(
  () => props.title || $t('pages.home.extra.workflow.task.defaultTitle'),
);
const businessForms = createBusinessFormRegistry<Component>({
  '/workflow/leave': LeaveDescription,
  '/workflow/leave/start': LeaveDescription,
});
/**
 * 高级筛选字段（默认收起，首行只留 SearchForm 自带的「关键词」输入）。
 * - 关键词走后端 Keyword：模糊匹配流程名称/编码、业务编码/标题、当前节点；
 * - 「分类」需传分类 ID（后端 long.TryParse 后才生效），业务端无分类列表接口，故不提供；
 * - 时间范围仅 task 三类接口支持（绑定 params[beginTime]/params[endTime]，过滤任务创建时间）。
 */
const fields = computed<SearchField[]>(() => {
  const baseFields: SearchField[] = [
    {
      label: $t('pages.home.extra.workflow.field.nodeName'),
      name: 'nodeName',
      placeholder: $t('pages.home.extra.workflow.field.nodeNamePlaceholder'),
    },
    {
      label: $t('pages.home.extra.workflow.field.flowCode'),
      name: 'flowCode',
      placeholder: $t('pages.home.extra.workflow.field.flowCodePlaceholder'),
    },
  ];
  if (props.panel === 'instances') {
    return baseFields;
  }
  return [
    ...baseFields,
    {
      label: $t('pages.home.extra.workflow.field.submitTime'),
      name: 'submitTime',
      transform: 'dayRange',
      type: 'dateRange',
    },
  ];
});

function registeredBusinessForm(formPath: string) {
  const path = normalizeBusinessFormPath(formPath);
  if (
    (path === '/workflow/leave' || path === '/workflow/leave/start') &&
    !hasAccess(['workflow:leave:query'])
  ) {
    return undefined;
  }
  return path ? businessForms.get(path) : undefined;
}

async function handleOpenBusiness(target: BusinessFormTarget) {
  try {
    if (await openBusinessForm(router, target)) {
      return;
    }
  } catch (cause) {
    console.error(cause);
  }
  message.error($t('pages.home.extra.workflow.task.openBusinessFormFailed'));
}

function handleSubmit(
  values: Record<string, any>,
  draft: Record<string, any>,
  search: () => void,
) {
  // SearchForm 已把时间范围转成 params.beginTime/endTime，这里整包同步；
  // 同时清空本次未提交的旧条件，避免收起字段后残留上一次的筛选值。
  for (const key of Object.keys(draft)) {
    if (!(key in values)) {
      draft[key] = '';
    }
  }
  Object.assign(draft, values);
  search();
}
</script>

<template>
  <Page
    :description="description"
    :icon="icon"
    :title="pageTitle"
    auto-content-height
    content-class="flex min-h-0 flex-col gap-3"
  >
    <component :is="view" @open-business="handleOpenBusiness">
      <template #filters="{ draft, reset, search }">
        <SearchForm
          :fields="fields"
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
