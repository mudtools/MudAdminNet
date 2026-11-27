<script setup lang="ts">
import { computed } from 'vue';
import { useRoute, useRouter } from 'vue-router';

import { Button, Empty } from '@/adapters/mobile-ui';
import { useSession } from '@/utils/inject';
import { safeRedirect } from '@/utils/route';

const session = useSession();
const route = useRoute();
const router = useRouter();
const redirect = computed(() => safeRedirect(route.query.redirect));

function login() {
  session.clearSession('logout');
  void router.replace({ name: 'login', query: { redirect: redirect.value } });
}
</script>

<template>
  <main class="center-page">
    <Empty image="error" description="登录状态已过期">
      <p>为保护账号安全，移动端会话已失效。重新登录后将返回原页面。</p>
      <Button type="primary" @click="login">重新登录</Button>
    </Empty>
  </main>
</template>

<style scoped>
.center-page {
  display: flex;
  align-items: center;
  justify-content: center;
  min-height: 100vh;
  padding: 24px;
}

.center-page :deep(p) {
  margin: 0 0 20px;
  font-size: 13px;
  line-height: 1.7;
  color: var(--van-text-color-2);
  text-align: center;
}
</style>
