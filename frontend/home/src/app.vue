<script lang="ts" setup>
import { workflowApiResolver } from '@/api/workflow';
import { BIZ_NAMESPACE } from '@/config';
import { antdLocale } from '@/locales';
import { useAccessStore } from '@/stores';
import { MudThemeProvider, PopupContext } from '@mud/ui/theme';
import { WorkflowProvider } from '@mud/workflow/provider';

defineOptions({ name: 'BizApp' });

const accessStore = useAccessStore();

function hasAccess(codes: string[]) {
  // 与后端超管约定一致：`*:*:*` 表示全部按钮权限。
  if (accessStore.accessCodes.includes('*:*:*')) {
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
      :namespace="BIZ_NAMESPACE"
    >
      <RouterView />
    </WorkflowProvider>
    <PopupContext />
  </MudThemeProvider>
</template>
