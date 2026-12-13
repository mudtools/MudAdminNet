<script setup lang="ts">
import { Page } from '@/components';

import AuthUserPanel from '../role-assign/index.vue';
import RolePanel from './role.vue';
</script>

<template>
  <Page
    :auto-content-height="true"
    content-class="flex flex-col xl:flex-row gap-3"
  >
    <RolePanel class="min-w-0 flex-1 overflow-hidden" />
    <AuthUserPanel class="hidden w-[360px] shrink-0 overflow-hidden xl:block" />
  </Page>
</template>
