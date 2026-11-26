<template>
  <VanActionBar
    class="mud-mobile-action-bar"
    :placeholder="placeholder"
    :safe-area-inset-bottom="safeAreaInsetBottom"
    :style="{ zIndex }"
  >
    <VanActionBarButton
      v-for="(action, index) in actions"
      :key="action.key"
      :type="action.type ?? 'default'"
      :text="action.text"
      :icon="action.icon"
      :color="action.color"
      :loading="loadingKeys.has(action.key) || action.loading"
      :disabled="action.disabled || loadingKeys.has(action.key)"
      :to="action.onClick ? undefined : action.to"
      :url="action.onClick ? undefined : action.url"
      :replace="action.replace"
      @click="handleClick(action, index)"
    />
    <slot />
  </VanActionBar>
</template>

<script setup lang="ts">
import { ref } from 'vue';
import { ActionBar as VanActionBar } from 'vant/es/action-bar';
import { ActionBarButton as VanActionBarButton } from 'vant/es/action-bar-button';
import type {
  MobileActionBarAction,
  MobileActionBarProps,
} from '../types';

const props = withDefaults(
  defineProps<MobileActionBarProps>(),
  {
    actions: () => [],
    placeholder: true,
    safeAreaInsetBottom: true,
    zIndex: 100,
  },
);

const emit = defineEmits<{
  action: [action: MobileActionBarAction, index: number];
  actionError: [error: unknown, action: MobileActionBarAction];
}>();

const loadingKeys = ref(new Set<string>());

async function handleClick(action: MobileActionBarAction, index: number) {
  if (action.disabled || action.loading || loadingKeys.value.has(action.key)) {
    return;
  }
  loadingKeys.value.add(action.key);
  emit('action', action, index);
  try {
    await action.onClick?.();
  } catch (error) {
    emit('actionError', error, action);
  } finally {
    loadingKeys.value.delete(action.key);
  }
}
</script>
