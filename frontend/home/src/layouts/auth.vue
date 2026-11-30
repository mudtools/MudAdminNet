<script lang="ts" setup>
import { computed } from 'vue';

import PeacockDisplay from '@/components/peacock-display.vue';
import { preferences } from '@/core/preferences';
import { AuthPageLayout } from '@mud/shell';

const appName = computed(() => preferences.app.name);
const logo = computed(() => preferences.logo.source);
const logoDark = computed(() => preferences.logo.sourceDark);
</script>

<template>
  <AuthPageLayout
    :app-name="appName"
    :logo="logo"
    :logo-dark="logoDark"
    page-description="集中处理待办、申请与消息"
    page-title="业务工作台"
  >
    <template #illustration>
      <PeacockDisplay />
    </template>
  </AuthPageLayout>
</template>
