<template>
  <section
    class="mud-mobile-page"
    :class="{
      'mud-mobile-page--with-navbar': navbar,
      'mud-mobile-page--tabbar': tabbar,
      'mud-mobile-page--actionbar': actionbar,
      'mud-mobile-page--scrollable': scrollable,
      'mud-mobile-page--safe-top': safeAreaInsetTop && !navbar,
    }"
  >
    <div v-if="navbar" class="mud-mobile-page__navbar">
      <slot name="navbar" />
    </div>
    <div class="mud-mobile-page__content">
      <slot />
    </div>
  </section>
</template>

<script setup lang="ts">
import type { MobilePageProps } from '../types';

withDefaults(defineProps<MobilePageProps>(), {
  navbar: false,
  scrollable: false,
  tabbar: false,
  actionbar: false,
  safeAreaInsetTop: true,
});
</script>

<style scoped>
.mud-mobile-page {
  display: flow-root;
  min-width: 0;
  min-height: 100%;
}

.mud-mobile-page--scrollable {
  height: 100%;
  overflow-y: auto;
  overscroll-behavior: contain;
}

.mud-mobile-page--safe-top {
  padding-top: calc(
    var(--mud-mobile-page-gutter) + env(safe-area-inset-top, 0px)
  );
}

.mud-mobile-page--with-navbar > .mud-mobile-page__content {
  padding-top: 0;
}
</style>
