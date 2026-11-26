<script setup lang="ts">
import { computed } from 'vue';
import { useRoute, useRouter } from 'vue-router';

import { showToast } from '@/adapters/mobile-ui';
import ErrorState from '@/components/ErrorState.vue';
import { useNetwork } from '@/utils/inject';
import { safeRedirect } from '@/utils/route';

const route = useRoute();
const router = useRouter();
const network = useNetwork();
const redirect = computed(() => safeRedirect(route.query.redirect));

async function retry() {
  if (!network.online) {
    showToast('网络仍未恢复，请检查网络设置');
    return;
  }
  await router.replace(redirect.value);
}
</script>

<template>
  <main class="offline-page">
    <ErrorState offline @retry="retry" />
    <p v-if="!network.online" class="tip">
      应用会监听网络恢复事件，已填写的办理意见将保留。
    </p>
  </main>
</template>

<style scoped>
.offline-page {
  min-height: 100vh;
  padding-top: 12vh;
}

.tip {
  margin: -30px 24px 0;
  font-size: 12px;
  color: var(--van-text-color-3);
  text-align: center;
}
</style>
