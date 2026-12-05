<script setup lang="ts">
withDefaults(defineProps<{ hint?: string }>(), {
  hint: '',
});
</script>

<template>
  <div class="mud-action-bar">
    <p v-if="hint" class="mud-action-bar__hint">{{ hint }}</p>
    <div class="mud-action-bar__actions">
      <slot />
    </div>
  </div>
</template>

<style scoped>
.mud-action-bar {
  padding: var(--mud-space-3) var(--mud-mobile-page-gutter)
    calc(var(--mud-space-3) + env(safe-area-inset-bottom));
  background: var(--mud-color-surface);
  border-top: 1px solid var(--mud-color-border);
}

.mud-action-bar__hint {
  margin: 0 0 var(--mud-space-2);
  font-size: var(--mud-font-size-xs);
  color: var(--mud-color-text-tertiary);
}

.mud-action-bar__actions {
  display: flex;
  flex-wrap: wrap;
  gap: var(--mud-space-3);
  align-items: center;
}

.mud-action-bar__actions > :deep(*) {
  flex: 1;
}
</style>
