<template>
  <VanPicker
    :model-value="modelValue"
    :columns="columns"
    :title="title"
    :loading="loading"
    :readonly="readonly"
    :allow-html="allowHtml"
    :columns-field-names="columnsFieldNames"
    :show-toolbar="showToolbar"
    :toolbar-position="toolbarPosition"
    :cancel-button-text="cancelButtonText"
    :confirm-button-text="confirmButtonText"
    :option-height="optionHeight"
    :visible-option-num="visibleOptionNum"
    :swipe-duration="swipeDuration"
    @update:model-value="emit('update:modelValue', $event)"
    @confirm="emit('confirm', $event)"
    @change="emit('change', $event)"
    @cancel="emit('cancel', $event)"
  />
</template>

<script setup lang="ts">
import { Picker as VanPicker } from 'vant/es/picker';
import type {
  MobilePickerProps,
  MobilePickerValue,
} from '../types';

withDefaults(defineProps<MobilePickerProps>(), {
  modelValue: () => [],
  columns: () => [],
  title: '请选择',
  loading: false,
  readonly: false,
  allowHtml: false,
  showToolbar: true,
  toolbarPosition: 'bottom',
  cancelButtonText: '取消',
  confirmButtonText: '确认',
  optionHeight: 44,
  visibleOptionNum: 6,
  swipeDuration: 1000,
});

const emit = defineEmits<{
  'update:modelValue': [value: MobilePickerValue];
  confirm: [
    selection: Parameters<NonNullable<MobilePickerProps['onConfirm']>>[0],
  ];
  change: [
    selection: Parameters<NonNullable<MobilePickerProps['onChange']>>[0],
  ];
  cancel: [
    selection: Parameters<NonNullable<MobilePickerProps['onCancel']>>[0],
  ];
}>();
</script>
