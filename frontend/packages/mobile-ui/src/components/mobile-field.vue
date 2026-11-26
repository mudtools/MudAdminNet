<script setup lang="ts">
import type { MobileFieldProps } from '../types';

import { Field as VanField } from 'vant/es/field';

withDefaults(defineProps<MobileFieldProps>(), {
  modelValue: '',
  type: 'text',
  required: false,
  disabled: false,
  readonly: false,
  clearable: false,
  border: true,
  center: false,
  isLink: false,
  labelAlign: 'left',
  inputAlign: 'left',
  showWordLimit: false,
});

const emit = defineEmits<{
  blur: [];
  clear: [];
  clickInput: [];
  clickLeftIcon: [];
  clickRightIcon: [];
  focus: [];
  'update:modelValue': [value: number | string];
}>();

function handleUpdate(value: number | string) {
  emit('update:modelValue', value);
}
</script>

<template>
  <VanField
    class="mud-mobile-field"
    :id="id"
    :name="name"
    :model-value="modelValue"
    :label="label"
    :title="title"
    :placeholder="placeholder"
    :type="type"
    :rows="rows"
    :required="required"
    :rules="rules"
    :disabled="disabled"
    :readonly="readonly"
    :clearable="clearable"
    :maxlength="maxlength"
    :min="min"
    :max="max"
    :autosize="autosize"
    :show-word-limit="showWordLimit"
    :left-icon="leftIcon"
    :right-icon="rightIcon"
    :icon="icon"
    :icon-prefix="iconPrefix"
    :border="border"
    :center="center"
    :is-link="isLink"
    :clickable="clickable"
    :label-width="labelWidth"
    :label-align="labelAlign"
    :input-align="inputAlign"
    :colon="colon"
    :error="error"
    :error-message="errorMessage"
    :error-message-align="errorMessageAlign"
    :autofocus="autofocus"
    :inputmode="inputmode"
    :enterkeyhint="enterkeyhint"
    :autocomplete="autocomplete"
    :autocapitalize="autocapitalize"
    :autocorrect="autocorrect"
    :spellcheck="spellcheck"
    :clear-trigger="clearTrigger"
    :format-trigger="formatTrigger"
    :formatter="formatter"
    :arrow-direction="arrowDirection"
    :value-class="valueClass"
    :label-class="labelClass"
    :title-class="titleClass"
    :title-style="titleStyle"
    @update:model-value="handleUpdate"
    @focus="emit('focus')"
    @blur="emit('blur')"
    @clear="emit('clear')"
    @click-input="emit('clickInput')"
    @click-left-icon="emit('clickLeftIcon')"
    @click-right-icon="emit('clickRightIcon')"
  >
    <template v-if="$slots.label" #label>
      <slot name="label" />
    </template>
    <template v-if="$slots.input" #input>
      <slot name="input" />
    </template>
    <template v-if="$slots['left-icon']" #left-icon>
      <slot name="left-icon" />
    </template>
    <template v-if="$slots['right-icon']" #right-icon>
      <slot name="right-icon" />
    </template>
    <template v-if="$slots.extra" #extra>
      <slot name="extra" />
    </template>
  </VanField>
</template>
