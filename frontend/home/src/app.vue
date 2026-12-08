<script lang="ts" setup>
import type { WorkflowTaskListKind } from '@mud/workflow/views';

import { useRouter } from 'vue-router';

import { workflowApiResolver } from '@/api/workflow';
import { BIZ_NAMESPACE } from '@/config';
import { BIZ_TASK_LIST_PATHS } from '@/constants/workflow-paths';
import { antdLocale, i18n } from '@/locales';
import { useAccessStore } from '@/stores';
import { ALL_PERMISSION_CODE } from '@mud/foundation';
import { MudThemeProvider, PopupContext } from '@mud/ui/theme';
import { WorkflowProvider } from '@mud/workflow/provider';

defineOptions({ name: 'BizApp' });

const accessStore = useAccessStore();
const router = useRouter();

const TASK_LIST_ROUTES: Record<WorkflowTaskListKind, string> =
  BIZ_TASK_LIST_PATHS;

/** 发起中心/统计徽标的跳转由业务端注入，共享包内不出现路由字面量。 */
function openTaskList(kind: WorkflowTaskListKind) {
  const path = TASK_LIST_ROUTES[kind];
  if (path) void router.push(path).catch(() => undefined);
}

function hasAccess(codes: string[]) {
  // 与后端超管约定一致：`*:*:*` 表示全部按钮权限。
  if (accessStore.accessCodes.includes(ALL_PERMISSION_CODE)) {
    return true;
  }
  return codes.every((code) => accessStore.accessCodes.includes(code));
}
</script>

<template>
  <MudThemeProvider :locale="antdLocale">
    <WorkflowProvider
      :api="workflowApiResolver"
      :has-access="hasAccess"
      :i18n="i18n"
      :namespace="BIZ_NAMESPACE"
      :open-task-list="openTaskList"
    >
      <RouterView />
    </WorkflowProvider>
    <PopupContext />
  </MudThemeProvider>
</template>
