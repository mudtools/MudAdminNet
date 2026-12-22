<script setup lang="ts">
import type { ID } from '@/api/common';

import { computed } from 'vue';
import { useRoute } from 'vue-router';

import { Page } from '@/components';

import AuthRolePanel from './auth-role-panel.vue';

const route = useRoute();

const userId = computed<ID | undefined>(() => {
  const raw = route.params.userId;
  return raw ? String(Array.isArray(raw) ? raw[0] : raw) : undefined;
});
</script>

<template>
  <Page :auto-content-height="true">
    <AuthRolePanel v-if="userId" :user-id="userId" />
  </Page>
</template>
