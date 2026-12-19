<script setup lang="ts">
import { computed } from 'vue';
import { useRoute, useRouter } from 'vue-router';

import MudErrorState from '@/components/MudErrorState.vue';
import { $t as t } from '@/locales';
import { useSession } from '@/utils/inject';
import { resolveAppRedirect } from '@/utils/route';

const session = useSession();
const route = useRoute();
const router = useRouter();
const redirect = computed(() =>
  resolveAppRedirect(route.query.redirect, '/', router),
);

function login() {
  session.clearSession('logout');
  // 提示走 query 传参：会话状态在清理时已被重置，靠 `loginExpired` 永远读不到。
  void router.replace({
    name: 'login',
    query: { notice: 'expired', redirect: redirect.value },
  });
}
</script>

<template>
  <main class="center-page">
    <MudErrorState
      :message="t('pages.app.errors.sessionExpiredMessage')"
      :retry-text="t('pages.app.errors.sessionExpiredRetry')"
      :title="t('pages.app.errors.sessionExpiredTitle')"
      @retry="login"
    />
  </main>
</template>

<style scoped>
.center-page {
  display: flex;
  align-items: center;
  justify-content: center;
  min-height: 100dvh;
  padding: var(--mud-space-6) var(--mud-mobile-page-gutter);
  background: var(--mud-color-background);
}
</style>
