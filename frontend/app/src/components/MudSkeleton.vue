<script setup lang="ts">
import { computed } from 'vue';

const props = withDefaults(
  defineProps<{
    avatar?: boolean;
    rows?: number;
    variant?: 'card' | 'detail' | 'list' | 'text';
  }>(),
  {
    avatar: false,
    rows: 3,
    variant: 'list',
  },
);

const rowKeys = computed(() =>
  Array.from({ length: Math.max(1, props.rows) }, (_, index) => index),
);
</script>

<template>
  <div class="mud-skeleton-group" :class="`is-${variant}`" aria-hidden="true">
    <div v-for="key in rowKeys" :key="key" class="mud-skeleton-row">
      <span v-if="avatar" class="mud-skeleton mud-skeleton-avatar" />
      <span class="mud-skeleton-lines">
        <span class="mud-skeleton mud-skeleton-line" />
        <span class="mud-skeleton mud-skeleton-line is-short" />
      </span>
    </div>
  </div>
</template>

<style scoped>
.mud-skeleton-group {
  display: flex;
  flex-direction: column;
  gap: var(--mud-space-3);
}

.mud-skeleton-group.is-card {
  padding: var(--mud-space-4);
  background: var(--mud-color-surface);
  border-radius: var(--mud-radius-lg);
}

.mud-skeleton-row {
  display: flex;
  gap: var(--mud-space-3);
  align-items: center;
}

.mud-skeleton-avatar {
  flex-shrink: 0;
  width: 40px;
  height: 40px;
  border-radius: var(--mud-radius-full);
}

.mud-skeleton-lines {
  display: flex;
  flex: 1;
  flex-direction: column;
  gap: var(--mud-space-2);
}

.mud-skeleton-line {
  width: 100%;
  height: 14px;
}

.mud-skeleton-line.is-short {
  width: 45%;
  height: 12px;
}

.mud-skeleton-group.is-detail .mud-skeleton-line {
  height: 18px;
}
</style>
