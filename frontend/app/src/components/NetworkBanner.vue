<script setup lang="ts">
import { computed } from 'vue';

import { Icon } from '@/adapters/mobile-ui';
import { useNetwork } from '@/utils/inject';

const network = useNetwork();
const text = computed(() =>
  network.online ? '网络已恢复' : '网络已断开，请恢复连接后重试',
);
</script>

<template>
  <div v-if="!network.online" class="network-banner" role="status">
    <Icon name="warning-o" />
    <span>{{ text }}</span>
  </div>
</template>

<style scoped>
.network-banner {
  align-items: center;
  background: #fff7e8;
  color: #ad6800;
  display: flex;
  font-size: 13px;
  gap: 6px;
  line-height: 1.5;
  min-height: 38px;
  padding: 8px 14px;
}
</style>
