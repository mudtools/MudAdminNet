<script setup lang="ts">
import { computed } from 'vue';
import { useRoute, useRouter } from 'vue-router';

import MudErrorState from '@/components/MudErrorState.vue';
import { $t as t } from '@/locales';
import { useNetwork } from '@/utils/inject';
import { resolveAppRedirect } from '@/utils/route';

const route = useRoute();
const router = useRouter();
const network = useNetwork();
const redirect = computed(() =>
  resolveAppRedirect(route.query.redirect, '/', router),
);

function retry() {
  if (!network.online) {
    // 仍离线时留在本页，避免「重试 → 目标页 → 又被守卫弹回离线页」的循环。
    return;
  }
  void router.replace(redirect.value);
}
</script>

<template>
  <main class="offline-page">
    <MudErrorState
      offline
      :message="t('pages.app.errors.offlineMessage')"
      :retry-text="t('pages.app.errors.offlineRetry')"
      :title="t('pages.app.errors.offlineTitle')"
      @retry="retry"
    />
  </main>
</template>

<style scoped>
.offline-page {
  display: flex;
  align-items: center;
  justify-content: center;
  min-height: 100dvh;
  padding: var(--mud-space-6) var(--mud-mobile-page-gutter);
  background: var(--mud-color-background);
}
</style>
