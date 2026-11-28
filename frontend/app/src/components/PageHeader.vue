<script setup lang="ts">
import { computed } from 'vue';
import { useRoute, useRouter } from 'vue-router';

import { NavBar } from '@/adapters/mobile-ui';
import { MOBILE_APP_NAME } from '@mud/core/branding';

const props = withDefaults(defineProps<{ back?: boolean; title?: string }>(), {
  back: false,
  title: '',
});
const route = useRoute();
const router = useRouter();
const pageTitle = computed(
  () => props.title || String(route.meta.title || MOBILE_APP_NAME),
);

function goBack() {
  if (window.history.length > 1) router.back();
  else void router.replace({ name: 'home' });
}
</script>

<template>
  <NavBar
    :left-arrow="back || route.name === 'task-detail'"
    :title="pageTitle"
    safe-area-inset-top
    @click-left="goBack"
  />
</template>
