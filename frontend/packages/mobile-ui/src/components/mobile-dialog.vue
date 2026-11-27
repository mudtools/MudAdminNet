<script setup lang="ts">
import type { MobileDialogProps } from '../types';

import { Dialog as VanDialog } from 'vant/es/dialog';

const props = withDefaults(defineProps<MobileDialogProps>(), {
  modelValue: false,
  title: '提示',
  message: '',
  theme: 'default',
  messageAlign: 'left',
  overlay: true,
  lockScroll: true,
  lazyRender: true,
  destroyOnClose: false,
  closeOnPopstate: true,
  closeOnClickOverlay: false,
  showCancelButton: true,
  cancelButtonText: '取消',
  cancelButtonDisabled: false,
  showConfirmButton: true,
  confirmButtonText: '确定',
  confirmButtonDisabled: false,
});

const emit = defineEmits<{
  cancel: [];
  confirm: [];
  'update:modelValue': [visible: boolean];
}>();

async function handleConfirm() {
  emit('confirm');
  if (props.onConfirm) {
    await props.onConfirm();
  }
  emit('update:modelValue', false);
}

async function handleCancel() {
  emit('cancel');
  if (props.onCancel) {
    await props.onCancel();
  }
  emit('update:modelValue', false);
}
</script>

<template>
  <VanDialog
    class="mud-mobile-dialog"
    :show="modelValue"
    :title="title"
    :message="message"
    :width="width"
    :theme="theme"
    :message-align="messageAlign"
    :z-index="zIndex"
    :overlay="overlay"
    :duration="duration"
    :teleport="teleport"
    :lock-scroll="lockScroll"
    :lazy-render="lazyRender"
    :destroy-on-close="destroyOnClose"
    :close-on-popstate="closeOnPopstate"
    :close-on-click-overlay="closeOnClickOverlay"
    :show-cancel-button="showCancelButton"
    :cancel-button-text="cancelButtonText"
    :cancel-button-color="cancelButtonColor"
    :cancel-button-disabled="cancelButtonDisabled"
    :show-confirm-button="showConfirmButton"
    :confirm-button-text="confirmButtonText"
    :confirm-button-color="confirmButtonColor"
    :confirm-button-disabled="confirmButtonDisabled"
    :overlay-style="overlayStyle"
    :before-close="beforeClose"
    @update:show="emit('update:modelValue', $event)"
    @confirm="handleConfirm"
    @cancel="handleCancel"
  />
</template>
