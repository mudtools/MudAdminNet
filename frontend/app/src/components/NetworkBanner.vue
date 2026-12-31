<script setup lang="ts">
import { onBeforeUnmount, onMounted, ref } from 'vue';

import { Icon } from '@/adapters/mobile-ui';
import { $t as t } from '@/locales';
import { useAppEventBus, useNetwork } from '@/utils/inject';

const network = useNetwork();
const events = useAppEventBus();
// network.online 是普通 getter，必须经 network:change 同步到 ref 才会触发重渲染
const offline = ref(!network.online);
let removeNetworkListener: (() => void) | undefined;

onMounted(() => {
  offline.value = !network.online;
  removeNetworkListener = events.on('network:change', (online) => {
    offline.value = !online;
  });
});

onBeforeUnmount(() => {
  removeNetworkListener?.();
  removeNetworkListener = undefined;
});
</script>

<template>
  <div v-if="offline" class="network-banner" role="status" aria-live="polite">
    <Icon name="warning-o" />
    <span>{{ t('pages.app.common.networkOfflineBanner') }}</span>
  </div>
</template>

<style scoped>
.network-banner {
  display: flex;
  gap: var(--mud-space-2);
  align-items: center;
  justify-content: center;
  min-height: 34px;
  padding: var(--mud-space-2) var(--mud-mobile-page-gutter);
  font-size: var(--mud-font-size-sm);
  line-height: var(--mud-line-height-base);
  color: var(--mud-color-warning-text);
  background: var(--mud-color-warning-soft);
}
</style>
