<script setup lang="ts">
import type { RouteLocationRaw } from 'vue-router';

import { computed } from 'vue';

import { Icon } from '@/adapters/mobile-ui';
import { $t as t } from '@/locales';

const props = withDefaults(
  defineProps<{
    icon?: string;
    iconColor?: string;
    meta?: string;
    subtitle?: string;
    title: string;
    to?: RouteLocationRaw;
    unread?: boolean;
  }>(),
  {
    icon: '',
    iconColor: '',
    meta: '',
    subtitle: '',
    unread: false,
  },
);

defineEmits<{ click: [event: MouseEvent] }>();

const tag = computed(() => (props.to ? 'RouterLink' : 'button'));
</script>

<template>
  <component
    :is="tag"
    class="mud-list-item"
    :to="to"
    :type="to ? undefined : 'button'"
    @click="$emit('click', $event)"
  >
    <span
      v-if="icon"
      class="mud-list-item__icon"
      :style="iconColor ? { color: iconColor } : undefined"
    >
      <Icon :name="icon" size="20" />
    </span>
    <span class="mud-list-item__main">
      <span class="mud-list-item__title">
        {{ title }}
        <span
          v-if="unread"
          class="mud-list-item__dot"
          role="img"
          :aria-label="t('pages.app.common.unread')"
        />
      </span>
      <span v-if="subtitle" class="mud-list-item__subtitle">{{
        subtitle
      }}</span>
    </span>
    <span class="mud-list-item__meta">
      <slot name="meta">{{ meta }}</slot>
      <Icon v-if="to" class="mud-list-item__arrow" name="arrow" />
    </span>
  </component>
</template>

<style scoped>
.mud-list-item {
  display: flex;
  gap: var(--mud-space-3);
  align-items: center;
  width: 100%;
  min-height: 56px;
  padding: var(--mud-space-3) var(--mud-space-4);
  font: inherit;
  color: var(--mud-color-text);
  text-align: left;
  text-decoration: none;
  background: var(--mud-color-surface);
  border: 0;
  border-radius: var(--mud-radius-md);
  transition: background-color var(--mud-duration-fast) var(--mud-ease-standard);
}

.mud-list-item:active {
  background: var(--mud-color-active);
}

.mud-list-item__icon {
  display: inline-flex;
  flex-shrink: 0;
  align-items: center;
  justify-content: center;
  width: 36px;
  height: 36px;
  color: var(--mud-color-primary);
  background: var(--mud-color-primary-soft);
  border-radius: var(--mud-radius-md);
}

.mud-list-item__main {
  display: flex;
  flex: 1;
  flex-direction: column;
  gap: 2px;
  min-width: 0;
}

.mud-list-item__title {
  display: flex;
  gap: var(--mud-space-2);
  align-items: center;
  font-size: var(--mud-font-size-medium);
  font-weight: var(--mud-font-weight-medium);
  line-height: var(--mud-line-height-tight);
}

.mud-list-item__subtitle {
  overflow: hidden;
  text-overflow: ellipsis;
  font-size: var(--mud-font-size-sm);
  color: var(--mud-color-text-tertiary);
  white-space: nowrap;
}

.mud-list-item__dot {
  flex-shrink: 0;
  width: 8px;
  height: 8px;
  background: var(--mud-color-danger);
  border-radius: var(--mud-radius-full);
}

.mud-list-item__meta {
  display: inline-flex;
  flex-shrink: 0;
  gap: var(--mud-space-1);
  align-items: center;
  font-size: var(--mud-font-size-sm);
  color: var(--mud-color-text-tertiary);
  white-space: nowrap;
}

.mud-list-item__arrow {
  color: var(--mud-color-text-disabled);
}
</style>
