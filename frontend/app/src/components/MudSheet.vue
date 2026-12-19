<script setup lang="ts">
import { Icon, Popup } from '@/adapters/mobile-ui';
import { $t as t } from '@/locales';

withDefaults(defineProps<{ modelValue: boolean; title?: string }>(), {
  title: '',
});

defineEmits<{ 'update:modelValue': [value: boolean] }>();
</script>

<template>
  <Popup
    class="mud-sheet"
    position="bottom"
    round
    safe-area-inset-bottom
    :show="modelValue"
    @update:show="$emit('update:modelValue', $event)"
  >
    <header v-if="title || $slots.header" class="mud-sheet__header">
      <slot name="header">
        <h2 class="mud-sheet__title">{{ title }}</h2>
      </slot>
      <button
        class="mud-sheet__close"
        :aria-label="t('pages.app.common.close')"
        type="button"
        @click="$emit('update:modelValue', false)"
      >
        <Icon name="cross" size="18" />
      </button>
    </header>
    <div class="mud-sheet__body">
      <slot />
    </div>
  </Popup>
</template>

<style scoped>
.mud-sheet {
  display: flex;
  flex-direction: column;
  max-height: 82vh;
}

.mud-sheet__header {
  display: flex;
  gap: var(--mud-space-3);
  align-items: center;
  justify-content: space-between;
  padding: var(--mud-space-4) var(--mud-mobile-page-gutter) var(--mud-space-2);
}

.mud-sheet__title {
  margin: 0;
  font-size: var(--mud-font-size-lg);
  font-weight: var(--mud-font-weight-semibold);
  color: var(--mud-color-text);
}

.mud-sheet__close {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  min-width: var(--mud-mobile-touch-target);
  min-height: var(--mud-mobile-touch-target);
  color: var(--mud-color-text-tertiary);
  background: none;
  border: 0;
}

.mud-sheet__body {
  padding: 0 var(--mud-mobile-page-gutter) var(--mud-space-4);
  overflow-y: auto;
}
</style>
