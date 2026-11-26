<template>
  <VanActionSheet
    class="mud-mobile-action-sheet"
    :show="modelValue"
    :actions="actions"
    :title="title"
    :description="description"
    :cancel-text="cancelText"
    :closeable="closeable"
    :close-icon="closeIcon"
    :round="round"
    :z-index="zIndex"
    :overlay="overlay"
    :duration="duration"
    :teleport="teleport"
    :lock-scroll="lockScroll"
    :lazy-render="lazyRender"
    :close-on-click-overlay="closeOnClickOverlay"
    :close-on-click-action="closeOnClickAction"
    :close-on-popstate="closeOnPopstate"
    :safe-area-inset-bottom="safeAreaInsetBottom"
    :overlay-style="overlayStyle"
    @update:show="emit('update:modelValue', $event)"
    @select="handleSelect"
    @cancel="emit('cancel')"
    @open="emit('open')"
    @opened="emit('opened')"
    @close="emit('close')"
    @closed="emit('closed')"
  />
</template>

<script setup lang="ts">
import { ActionSheet as VanActionSheet } from 'vant/es/action-sheet';
import type {
  MobileActionSheetAction,
  MobileActionSheetProps,
} from '../types';

const props = withDefaults(
  defineProps<MobileActionSheetProps>(),
  {
    modelValue: false,
    actions: () => [],
    cancelText: '取消',
    closeable: true,
    closeIcon: 'cross',
    round: true,
    overlay: true,
    lockScroll: true,
    lazyRender: true,
    closeOnClickOverlay: true,
    closeOnClickAction: true,
    closeOnPopstate: true,
    safeAreaInsetBottom: true,
  },
);

const emit = defineEmits<{
  'update:modelValue': [visible: boolean];
  select: [action: MobileActionSheetAction, index: number];
  cancel: [];
  open: [];
  opened: [];
  close: [];
  closed: [];
}>();

function handleSelect(action: MobileActionSheetAction) {
  const index = props.actions.findIndex(
    (candidate) =>
      candidate.name === action.name && candidate.subname === action.subname,
  );
  emit('select', action, index);
}
</script>
