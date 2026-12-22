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
    <!-- 右栏按视口伸展并保底 500px，避免授权用户表与检索区被挤压裁切 -->
    <AuthUserPanel
      class="hidden w-[clamp(500px,40%,560px)] shrink-0 overflow-hidden xl:block"
    />
    <AuthUserDrawer />
  </Page>
</template>
