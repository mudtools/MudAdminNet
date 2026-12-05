<script setup lang="ts">
withDefaults(
  defineProps<{ action?: string; subtitle?: string; title: string }>(),
  {
    action: '',
    subtitle: '',
  },
);

defineEmits<{ action: [] }>();
</script>

<template>
  <div class="mud-section-title">
    <div class="mud-section-title__texts">
      <h2 class="mud-section-title__title">{{ title }}</h2>
      <p v-if="subtitle" class="mud-section-title__subtitle">{{ subtitle }}</p>
    </div>
    <button
      v-if="action || $slots.action"
      class="mud-section-title__action"
      type="button"
      @click="$emit('action')"
    >
      <slot name="action">{{ action }}</slot>
    </button>
  </div>
</template>

<style scoped>
.mud-section-title {
  display: flex;
  gap: var(--mud-space-3);
  align-items: baseline;
  justify-content: space-between;
  padding: var(--mud-space-2) var(--mud-mobile-page-gutter) var(--mud-space-2);
}

.mud-section-title__title {
  margin: 0;
  font-size: var(--mud-font-size-medium);
  font-weight: var(--mud-font-weight-semibold);
  line-height: var(--mud-line-height-tight);
  color: var(--mud-color-text);
}

.mud-section-title__subtitle {
  margin: var(--mud-space-1) 0 0;
  font-size: var(--mud-font-size-xs);
  color: var(--mud-color-text-tertiary);
}

.mud-section-title__action {
  flex-shrink: 0;
  min-height: var(--mud-mobile-touch-target);
  padding: 0 var(--mud-space-2);
  font-size: var(--mud-font-size-sm);
  color: var(--mud-color-primary);
  background: none;
  border: 0;
}
</style>
