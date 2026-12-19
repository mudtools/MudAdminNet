<script setup lang="ts">
import { computed } from 'vue';

import { Button, Icon } from '@/adapters/mobile-ui';
import { $t as t } from '@/locales';

const props = withDefaults(
  defineProps<{
    message?: string;
    offline?: boolean;
    retryText?: string;
    title?: string;
  }>(),
  {
    message: '',
    offline: false,
    retryText: '',
    title: '',
  },
);

defineEmits<{ retry: [] }>();

const resolvedTitle = computed(() =>
  props.title
    ? props.title
    : props.offline
      ? t('pages.app.common.offlineTitle')
      : t('pages.app.common.loadFailedTitle'),
);
const resolvedMessage = computed(
  () => props.message || t('pages.app.common.pageLoadFailed'),
);
const resolvedRetryText = computed(
  () => props.retryText || t('pages.app.common.reload'),
);
</script>

<template>
  <div class="mud-error-state" role="alert">
    <span class="mud-error-state__icon" :class="{ 'is-offline': offline }">
      <Icon :name="offline ? 'wifi-o' : 'warning-o'" size="30" />
    </span>
    <h2 class="mud-error-state__title">{{ resolvedTitle }}</h2>
    <p class="mud-error-state__message">{{ resolvedMessage }}</p>
    <Button
      class="mud-error-state__retry"
      round
      type="primary"
      @click="$emit('retry')"
    >
      {{ resolvedRetryText }}
    </Button>
  </div>
</template>

<style scoped>
.mud-error-state {
  display: flex;
  flex-direction: column;
  gap: var(--mud-space-2);
  align-items: center;
  justify-content: center;
  min-height: 45vh;
  padding: var(--mud-space-6) var(--mud-space-5);
  text-align: center;
}

.mud-error-state__icon {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  width: 64px;
  height: 64px;
  margin-bottom: var(--mud-space-2);
  color: var(--mud-color-danger);
  background: var(--mud-color-danger-soft);
  border-radius: var(--mud-radius-full);
}

.mud-error-state__icon.is-offline {
  color: var(--mud-color-warning-text);
  background: var(--mud-color-warning-soft);
}

.mud-error-state__title {
  margin: 0;
  font-size: var(--mud-font-size-lg);
  font-weight: var(--mud-font-weight-semibold);
  color: var(--mud-color-text);
}

.mud-error-state__message {
  max-width: 280px;
  margin: 0;
  font-size: var(--mud-font-size-sm);
  line-height: var(--mud-line-height-relaxed);
  color: var(--mud-color-text-tertiary);
}

.mud-error-state__retry {
  min-height: var(--mud-mobile-touch-target);
  margin-top: var(--mud-space-3);
}
</style>
