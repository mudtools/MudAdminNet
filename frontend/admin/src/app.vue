<script lang="ts" setup>
import { workflowApiResolver } from '@/api/workflow/resolver';
import { antdLocale, i18n } from '@/locales';
import { appNamespace } from '@/runtime-storage';
import { useAccessStore } from '@/stores/modules/access';
import { ALL_PERMISSION_CODE } from '@mud/foundation';
import { MudThemeProvider, PopupContext } from '@mud/ui/theme';
import { WorkflowProvider } from '@mud/workflow/provider';
import { Spin } from 'antdv-next';
import { storeToRefs } from 'pinia';

import { useGlobalLoadingStore } from './stores/loading';

defineOptions({ name: 'App' });

const loadingStore = useGlobalLoadingStore();
const accessStore = useAccessStore();
const { globalLoading } = storeToRefs(loadingStore);

function hasAccess(codes: string[]) {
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
      :namespace="appNamespace"
    >
      <RouterView />
    </WorkflowProvider>
    <PopupContext />
    <!-- 全局 loading 遮罩 -->
    <Spin
      :fullscreen="true"
      :spinning="globalLoading"
      :delay="300"
      size="large"
    />
  </MudThemeProvider>
</template>
