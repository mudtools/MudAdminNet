<script setup lang="ts">
import { Icon } from '@/adapters/mobile-ui';
import { $t as t } from '@/locales';

withDefaults(defineProps<{ modelValue: string; placeholder?: string }>(), {
  placeholder: '',
});

defineEmits<{
  search: [value: string];
  'update:modelValue': [value: string];
}>();
</script>

<template>
  <label class="mud-search-bar">
    <Icon class="mud-search-bar__icon" name="search" size="18" />
    <input
      class="mud-search-bar__input"
      :aria-label="placeholder || t('pages.app.common.search')"
      enterkeyhint="search"
      :placeholder="placeholder || t('pages.app.common.search')"
      type="search"
      :value="modelValue"
      @input="
        $emit('update:modelValue', ($event.target as HTMLInputElement).value)
      "
      @keydown.enter.prevent="
        $emit('search', ($event.target as HTMLInputElement).value)
      "
    />
    <button
      v-if="modelValue"
      class="mud-search-bar__clear"
      :aria-label="t('pages.app.common.clearSearch')"
      type="button"
      @click="$emit('update:modelValue', '')"
    >
      <Icon name="clear" size="16" />
    </button>
  </label>
</template>

<style scoped>
.mud-search-bar {
  display: flex;
  gap: var(--mud-space-2);
  align-items: center;
  min-height: var(--mud-mobile-touch-target);
  padding: 0 var(--mud-space-3);
  background: var(--mud-color-surface-sunken);
  border: 1px solid transparent;
  border-radius: var(--mud-radius-full);
  transition: border-color var(--mud-duration-fast) var(--mud-ease-standard);
}

.mud-search-bar:focus-within {
  border-color: var(--mud-color-primary);
}

.mud-search-bar__icon {
  flex-shrink: 0;
  color: var(--mud-color-text-tertiary);
}

.mud-search-bar__input {
  flex: 1;
  min-width: 0;
  font-size: var(--mud-font-size-medium);
  color: var(--mud-color-text);
  outline: none;
  background: transparent;
  border: 0;
}

.mud-search-bar__input::placeholder {
  color: var(--mud-color-text-tertiary);
}

.mud-search-bar__clear {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  min-width: 28px;
  min-height: 28px;
  color: var(--mud-color-text-tertiary);
  background: none;
  border: 0;
}
</style>
