<script setup lang="ts">
export interface MudSegmentedOption {
  badge?: number | string;
  label: string;
  value: number | string;
}

defineProps<{ modelValue: number | string; options: MudSegmentedOption[] }>();

defineEmits<{ 'update:modelValue': [value: number | string] }>();
</script>

<template>
  <div class="mud-segmented" role="tablist">
    <button
      v-for="option in options"
      :key="option.value"
      class="mud-segmented__item"
      :class="{ 'is-active': option.value === modelValue }"
      :aria-selected="option.value === modelValue"
      role="tab"
      type="button"
      @click="$emit('update:modelValue', option.value)"
    >
      <span>{{ option.label }}</span>
      <span
        v-if="option.badge !== undefined && option.badge !== ''"
        class="mud-segmented__badge"
      >
        {{ option.badge }}
      </span>
    </button>
  </div>
</template>

<style scoped>
.mud-segmented {
  display: flex;
  gap: 2px;
  padding: 3px;
  background: var(--mud-color-surface-sunken);
  border-radius: var(--mud-radius-full);
}

.mud-segmented__item {
  display: inline-flex;
  flex: 1;
  gap: var(--mud-space-1);
  align-items: center;
  justify-content: center;
  min-height: 36px;
  padding: 0 var(--mud-space-3);
  font-size: var(--mud-font-size-sm);
  color: var(--mud-color-text-secondary);
  background: transparent;
  border: 0;
  border-radius: var(--mud-radius-full);
  transition:
    background-color var(--mud-duration-fast) var(--mud-ease-standard),
    color var(--mud-duration-fast) var(--mud-ease-standard);
}

.mud-segmented__item.is-active {
  font-weight: var(--mud-font-weight-semibold);
  color: var(--mud-color-primary);
  background: var(--mud-color-surface);
  box-shadow: var(--mud-shadow-sm);
}

.mud-segmented__badge {
  min-width: 18px;
  padding: 0 5px;
  font-size: 11px;
  line-height: 18px;
  color: var(--mud-color-primary);
  background: var(--mud-color-primary-soft);
  border-radius: var(--mud-radius-full);
}
</style>
