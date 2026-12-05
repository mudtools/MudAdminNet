<script setup lang="ts">
import PageHeader from '@/components/PageHeader.vue';

withDefaults(
  defineProps<{
    back?: boolean;
    header?: boolean;
    padded?: boolean;
    title?: string;
  }>(),
  {
    back: false,
    header: true,
    padded: false,
    title: '',
  },
);
</script>

<template>
  <div class="mud-page">
    <PageHeader v-if="header" :back="back" :title="title">
      <template v-if="$slots['header-right']" #right>
        <slot name="header-right" />
      </template>
    </PageHeader>
    <div class="mud-page__body" :class="{ 'is-padded': padded }">
      <slot />
    </div>
    <div v-if="$slots.footer" class="mud-page__footer">
      <slot name="footer" />
    </div>
  </div>
</template>

<style scoped>
.mud-page {
  display: flex;
  flex-direction: column;
  min-height: 100%;
}

.mud-page__body {
  flex: 1;
}

.mud-page__body.is-padded {
  padding: var(--mud-space-4) var(--mud-mobile-page-gutter);
}

.mud-page__footer {
  position: sticky;
  bottom: 0;
  z-index: var(--mud-z-header);
}
</style>
