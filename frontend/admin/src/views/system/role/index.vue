<script setup lang="ts">
import { Page, useVbenDrawer } from '@/components';

import AuthUserPanel from '../role-assign/index.vue';
import authUserDrawer from './auth-user-drawer.vue';
import RolePanel from './role.vue';

const [AuthUserDrawer, authUserDrawerApi] = useVbenDrawer({
  connectedComponent: authUserDrawer,
});
</script>

<template>
  <Page
    :auto-content-height="true"
    content-class="flex flex-col xl:flex-row gap-3"
  >
    <RolePanel
      class="min-w-0 flex-1 overflow-hidden"
      @open-auth-user="authUserDrawerApi.open()"
    />
    <AuthUserPanel class="hidden w-[360px] shrink-0 overflow-hidden xl:block" />
    <AuthUserDrawer />
  </Page>
</template>
