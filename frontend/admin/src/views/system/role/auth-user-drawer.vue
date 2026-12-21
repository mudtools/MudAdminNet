<script setup lang="ts">
import { useVbenDrawer } from '@/components';

import AuthUserPanel from '../role-assign/index.vue';

const [BasicDrawer] = useVbenDrawer();
</script>

<template>
  <BasicDrawer
    :size="600"
    :title="$t('pages.system.roleAssign.authorizeUsers')"
  >
    <AuthUserPanel />
  </BasicDrawer>
</template>
