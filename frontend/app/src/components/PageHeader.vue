<script setup lang="ts">
import { computed } from 'vue';
import { useRoute, useRouter } from 'vue-router';

import { NavBar } from '@/adapters/mobile-ui';
import { useAppName } from '@/composables/use-app-name';

const props = withDefaults(defineProps<{ back?: boolean; title?: string }>(), {
  back: false,
  title: '',
});
const route = useRoute();
const router = useRouter();
const appName = useAppName();
const pageTitle = computed(
  () => props.title || String(route.meta.title || appName.value),
);
const showBack = computed(() => props.back || route.name === 'task-detail');

function goBack() {
  if (window.history.length > 1) router.back();
  else void router.replace({ name: 'home' });
}
</script>

<template>
  <NavBar
    class="mud-page-header"
    :left-arrow="showBack"
    :title="pageTitle"
    safe-area-inset-top
    @click-left="goBack"
  >
    <template v-if="$slots.right" #right>
      <slot name="right" />
    </template>
  </NavBar>
</template>

<style scoped>
.mud-page-header {
  position: sticky;
  top: 0;
  z-index: var(--mud-z-header);
  background: var(--mud-color-surface);
}

.mud-page-header :deep(.van-nav-bar__title) {
  font-weight: var(--mud-font-weight-semibold);
}

.mud-page-header :deep(.van-nav-bar__text),
.mud-page-header :deep(.van-nav-bar .van-icon) {
  color: var(--mud-color-text);
}
</style>
