<script setup lang="ts">
import { Icon } from '@/adapters/mobile-ui';
import { $t as t } from '@/locales';

withDefaults(
  defineProps<{ description?: string; icon?: string; title?: string }>(),
  {
    description: '',
    icon: 'description',
    title: '',
  },
);
</script>

<template>
  <div class="mud-empty-state" role="status">
    <span class="mud-empty-state__icon">
      <Icon :name="icon" size="30" />
    </span>
    <h2 class="mud-empty-state__title">
      {{ title || t('pages.app.common.emptyContent') }}
    </h2>
    <p v-if="description" class="mud-empty-state__description">
      {{ description }}
    </p>
    <div v-if="$slots.action" class="mud-empty-state__action">
      <slot name="action" />
    </div>
  </div>
</template>

<style scoped>
.mud-empty-state {
  display: flex;
  flex-direction: column;
  gap: var(--mud-space-2);
  align-items: center;
  justify-content: center;
  padding: var(--mud-space-7) var(--mud-space-5);
  text-align: center;
}

.mud-empty-state__icon {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  width: 64px;
  height: 64px;
  margin-bottom: var(--mud-space-2);
  color: var(--mud-color-text-tertiary);
  background: var(--mud-color-surface-sunken);
  border-radius: var(--mud-radius-full);
}

.mud-empty-state__title {
  margin: 0;
  font-size: var(--mud-font-size-lg);
  font-weight: var(--mud-font-weight-semibold);
  color: var(--mud-color-text);
}

.mud-empty-state__description {
  max-width: 260px;
  margin: 0;
  font-size: var(--mud-font-size-sm);
  line-height: var(--mud-line-height-relaxed);
  color: var(--mud-color-text-tertiary);
}

.mud-empty-state__action {
  margin-top: var(--mud-space-3);
}
</style>
