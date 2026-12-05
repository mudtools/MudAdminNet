<script setup lang="ts">
import { computed } from 'vue';
import { useRoute, useRouter } from 'vue-router';

import MudErrorState from '@/components/MudErrorState.vue';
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
      message="为保护账号安全，移动端会话已失效。重新登录后将返回原页面。"
      retry-text="重新登录"
      title="登录状态已过期"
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
