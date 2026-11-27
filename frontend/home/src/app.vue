<script lang="ts" setup>
import { workflowApiResolver } from '@/api/workflow';
import { antdLocale } from '@/locales';
import { useAccessStore } from '@/stores';
import { WorkflowProvider } from '@mud/workflow/provider';
import { App, ConfigProvider } from 'antdv-next';

defineOptions({ name: 'BizApp' });

const accessStore = useAccessStore();

function hasAccess(codes: string[]) {
  return codes.every((code) => accessStore.accessCodes.includes(code));
}
</script>

<template>
  <ConfigProvider
    :locale="antdLocale"
    :theme="{ cssVar: { key: 'ant' }, hashed: false }"
  >
    <App>
      <WorkflowProvider :api="workflowApiResolver" :has-access="hasAccess">
        <RouterView />
      </WorkflowProvider>
    </App>
  </ConfigProvider>
</template>
