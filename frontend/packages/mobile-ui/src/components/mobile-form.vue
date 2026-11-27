<script setup lang="ts">
import type { FormInstance } from 'vant/es/form';
import type { FormExpose } from 'vant/es/form/types';

import type { MobileFormProps } from '../types';

import { ref } from 'vue';

import { Form as VanForm } from 'vant/es/form';

withDefaults(defineProps<MobileFormProps>(), {
  colon: false,
  disabled: false,
  readonly: false,
  showError: true,
  labelAlign: 'left',
  inputAlign: 'left',
  scrollToError: true,
  validateFirst: true,
  submitOnEnter: true,
  showErrorMessage: true,
  errorMessageAlign: 'left',
  validateTrigger: 'onBlur',
});

const emit = defineEmits<{
  failed: [];
  submit: [];
}>();

const formRef = ref<FormInstance>();

function form() {
  if (!formRef.value) throw new Error('MobileForm 尚未挂载');
  return formRef.value;
}

defineExpose({
  submit: () => form().submit(),
  validate: (name?: string | string[]) => form().validate(name),
  getValues: () => form().getValues(),
  scrollToField: (name: string, options?: boolean | ScrollIntoViewOptions) =>
    form().scrollToField(name, options),
  resetValidation: (name?: string | string[]) => form().resetValidation(name),
  getValidationStatus: () => form().getValidationStatus(),
} satisfies FormExpose);
</script>

<template>
  <VanForm
    ref="formRef"
    class="mud-mobile-form"
    :colon="colon"
    :disabled="disabled"
    :readonly="readonly"
    :required="required"
    :show-error="showError"
    :label-width="labelWidth"
    :label-align="labelAlign"
    :input-align="inputAlign"
    :scroll-to-error="scrollToError"
    :scroll-to-error-position="scrollToErrorPosition"
    :validate-first="validateFirst"
    :submit-on-enter="submitOnEnter"
    :show-error-message="showErrorMessage"
    :error-message-align="errorMessageAlign"
    :validate-trigger="validateTrigger"
    @submit="emit('submit')"
    @failed="emit('failed')"
  >
    <slot />
  </VanForm>
</template>
