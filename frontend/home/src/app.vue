<script lang="ts" setup>
import { workflowApiResolver } from '@/api/workflow';
import { antdLocale } from '@/locales';
import { useAccessStore } from '@/stores';
import { MudThemeProvider, PopupContext } from '@mud/ui/theme';
import { WorkflowProvider } from '@mud/workflow/provider';

defineOptions({ name: 'BizApp' });

const accessStore = useAccessStore();

function hasAccess(codes: string[]) {
  return codes.every((code) => accessStore.accessCodes.includes(code));
}
</script>

<template>
  <MudThemeProvider :locale="antdLocale">
    <WorkflowProvider :api="workflowApiResolver" :has-access="hasAccess">
      <RouterView />
    </WorkflowProvider>
    <PopupContext />
  </MudThemeProvider>
</template>
