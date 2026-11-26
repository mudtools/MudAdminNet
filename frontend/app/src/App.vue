<script setup lang="ts">
import { onMounted, onUnmounted } from 'vue';

import { NetworkBanner } from '@/components/NetworkBanner';
import { useNetwork } from '@/utils/inject';

const network = useNetwork();

onMounted(() => void network.start());
onUnmounted(() => void network.stop());
</script>

<template>
  <NetworkBanner />
  <RouterView />
</template>
