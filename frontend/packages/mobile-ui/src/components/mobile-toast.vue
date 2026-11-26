<template>
  <VanToast
    class="mud-mobile-toast"
    :show="modelValue"
    :message="message"
    :type="type"
    :icon="icon"
    :icon-size="iconSize"
    :duration="duration"
    :position="position"
    :teleport="teleport"
    :word-break="wordBreak"
    :loading-type="loadingType"
    :forbid-click="forbidClick"
    :close-on-click="closeOnClick"
    :close-on-click-overlay="closeOnClickOverlay"
    :overlay="overlay"
    :overlay-class="overlayClass"
    :overlay-style="overlayStyle"
    :z-index="zIndex"
    :class-name="className"
    :transition="transition"
    :icon-prefix="iconPrefix"
    @update:show="handleUpdate"
  />
</template>

<script setup lang="ts">
import { Toast as VanToast } from 'vant/es/toast';
import type { MobileToastProps } from '../types';

const props = withDefaults(defineProps<MobileToastProps>(), {
  modelValue: false,
  message: '',
  type: 'text',
  duration: 2000,
  position: 'middle',
  loadingType: 'circular',
  forbidClick: false,
  closeOnClick: false,
  closeOnClickOverlay: false,
  overlay: false,
});

const emit = defineEmits<{
  'update:modelValue': [visible: boolean];
  close: [];
}>();

function handleUpdate(visible: boolean) {
  emit('update:modelValue', visible);
  if (!visible) {
    props.onClose?.();
    emit('close');
  }
}
</script>
