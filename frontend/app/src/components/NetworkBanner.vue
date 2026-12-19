<script setup lang="ts">
import { Icon } from '@/adapters/mobile-ui';
import { $t as t } from '@/locales';
import { useNetwork } from '@/utils/inject';

const network = useNetwork();
</script>

<template>
  <div
    v-if="!network.online"
    class="network-banner"
    role="status"
    aria-live="polite"
  >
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
