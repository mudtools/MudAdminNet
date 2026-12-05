<script setup lang="ts">
withDefaults(
  defineProps<{
    elevated?: boolean;
    padded?: boolean;
    subtitle?: string;
    title?: string;
  }>(),
  {
    elevated: false,
    padded: true,
    subtitle: '',
    title: '',
  },
);
</script>

<template>
  <section class="mud-card" :class="{ 'is-elevated': elevated }">
    <header v-if="title || $slots.extra" class="mud-card__header">
      <div class="mud-card__titles">
        <h3 v-if="title" class="mud-card__title">{{ title }}</h3>
        <p v-if="subtitle" class="mud-card__subtitle">{{ subtitle }}</p>
      </div>
      <slot name="extra" />
    </header>
    <div class="mud-card__body" :class="{ 'is-padded': padded }">
      <slot />
    </div>
  </section>
</template>

<style scoped>
.mud-card {
  background: var(--mud-color-surface);
  border: 1px solid var(--mud-color-border);
  border-radius: var(--mud-radius-lg);
}

.mud-card.is-elevated {
  border-color: transparent;
  box-shadow: var(--mud-shadow-sm);
}

.mud-card__header {
  display: flex;
  gap: var(--mud-space-3);
  align-items: flex-start;
  justify-content: space-between;
  padding: var(--mud-space-4) var(--mud-space-4) 0;
}

.mud-card__title {
  margin: 0;
  font-size: var(--mud-font-size-lg);
  font-weight: var(--mud-font-weight-semibold);
  line-height: var(--mud-line-height-tight);
  color: var(--mud-color-text);
}

.mud-card__subtitle {
  margin: var(--mud-space-1) 0 0;
  font-size: var(--mud-font-size-sm);
  color: var(--mud-color-text-tertiary);
}

.mud-card__body.is-padded {
  padding: var(--mud-space-4);
}
</style>
