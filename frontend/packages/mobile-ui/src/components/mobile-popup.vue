<script setup lang="ts">
import type { MobilePopupProps } from '../types';

import { Popup as VanPopup } from 'vant/es/popup';

withDefaults(defineProps<MobilePopupProps>(), {
  modelValue: false,
  position: 'center',
  round: true,
  closeable: false,
  closeIcon: 'cross',
  closeIconPosition: 'top-right',
  overlay: true,
  lockScroll: true,
  lazyRender: true,
  destroyOnClose: false,
  safeAreaInsetTop: false,
  safeAreaInsetBottom: false,
  closeOnClickOverlay: true,
  closeOnPopstate: false,
});

const emit = defineEmits<{
  clickCloseIcon: [];
  clickOverlay: [];
  close: [];
  closed: [];
  open: [];
  opened: [];
  'update:modelValue': [visible: boolean];
}>();
</script>

<template>
  <VanPopup
    class="mud-mobile-popup"
    :class="`mud-mobile-popup--${position}`"
    :show="modelValue"
    :position="position"
    :round="round"
    :closeable="closeable"
    :close-icon="closeIcon"
    :close-icon-position="closeIconPosition"
    :title="title"
    :z-index="zIndex"
    :overlay="overlay"
    :duration="duration"
    :teleport="teleport"
    :lock-scroll="lockScroll"
    :lazy-render="lazyRender"
    :destroy-on-close="destroyOnClose"
    :safe-area-inset-top="safeAreaInsetTop"
    :safe-area-inset-bottom="safeAreaInsetBottom"
    :close-on-click-overlay="closeOnClickOverlay"
    :close-on-popstate="closeOnPopstate"
    :overlay-style="overlayStyle"
    @update:show="emit('update:modelValue', $event)"
    @open="emit('open')"
    @opened="emit('opened')"
    @close="emit('close')"
    @closed="emit('closed')"
    @click-overlay="emit('clickOverlay')"
    @click-close-icon="emit('clickCloseIcon')"
  >
    <div class="mud-mobile-popup__body">
      <div v-if="title" class="mud-mobile-popup__title">{{ title }}</div>
      <slot />
    </div>
  </VanPopup>
</template>

<style scoped>
.mud-mobile-popup__body {
  min-width: 0;
}

.mud-mobile-popup__title {
  padding: 16px;
  font-size: 17px;
  font-weight: 600;
  text-align: center;
}

.mud-mobile-popup--bottom .mud-mobile-popup__body {
  padding: 0 16px 16px;
}

.mud-mobile-popup--center .mud-mobile-popup__body {
  max-height: 80vh;
  overflow: auto;
}

@media (max-width: 374px) {
  .mud-mobile-popup--center .mud-mobile-popup__body {
    padding: 12px;
  }
}
</style>
