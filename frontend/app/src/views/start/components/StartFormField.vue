<script setup lang="ts">
import type { StartFormNode } from '@/services/start-form';

import { computed } from 'vue';

import { Field, Icon } from '@/adapters/mobile-ui';
import { $t as t } from '@/locales';
import StartFormDateField from '@/views/start/components/StartFormDateField.vue';
import StartFormOptionField from '@/views/start/components/StartFormOptionField.vue';
import StartFormUploadField from '@/views/start/components/StartFormUploadField.vue';

const props = defineProps<{
  disabled: boolean;
  error?: string;
  modelValue: unknown;
  node: StartFormNode;
}>();

const emit = defineEmits<{ 'update:modelValue': [value: unknown] }>();

const RATE_MAX = 5;

const inputId = computed(() => `start-form-${props.node.key}`);
const isDisabled = computed(() => props.disabled || props.node.disabled);

const textControls = new Set(['password', 'text', 'textarea']);
const isTextLike = computed(() => textControls.has(props.node.control));
const isNumber = computed(() => props.node.control === 'number');
const isOption = computed(
  () => props.node.control === 'single' || props.node.control === 'multi',
);
const isDate = computed(() =>
  ['date', 'dateRange', 'time', 'timeRange'].includes(props.node.control),
);
const isSwitch = computed(() => props.node.control === 'switch');
const isSlider = computed(() => props.node.control === 'slider');
const isRate = computed(() => props.node.control === 'rate');
const isUpload = computed(() => props.node.control === 'upload');
const isBillCode = computed(() => props.node.control === 'billCode');
const isUnsupported = computed(() => props.node.control === 'unsupported');

/** 只有真正渲染成单个 input 的控件才用 `<label for>` 关联。 */
const isLabelledInput = computed(
  () =>
    isTextLike.value ||
    isNumber.value ||
    props.node.control === 'date' ||
    props.node.control === 'time',
);

const textValue = computed(() => {
  const value = props.modelValue;
  if (typeof value === 'string') return value;
  if (value === null || value === undefined) return '';
  return String(value);
});

const numberText = computed(() =>
  typeof props.modelValue === 'number' && Number.isFinite(props.modelValue)
    ? String(props.modelValue)
    : '',
);

const sliderValue = computed(() =>
  typeof props.modelValue === 'number' && Number.isFinite(props.modelValue)
    ? props.modelValue
    : Number(props.node.min ?? 0),
);

const rateSteps = computed(() => {
  const max = typeof props.node.max === 'number' ? props.node.max : RATE_MAX;
  return Array.from(
    { length: Math.max(1, Math.min(max, 10)) },
    (_, i) => i + 1,
  );
});

const rateValue = computed(() =>
  typeof props.modelValue === 'number' && Number.isFinite(props.modelValue)
    ? props.modelValue
    : 0,
);

const switchChecked = computed(() => props.modelValue === true);

function onNumber(value: string) {
  const text = value.trim();
  if (!text) {
    emit('update:modelValue', null);
    return;
  }
  const next = Number(text);
  emit('update:modelValue', Number.isFinite(next) ? next : null);
}

function onRange(event: Event) {
  const next = Number((event.target as HTMLInputElement).value);
  emit('update:modelValue', Number.isFinite(next) ? next : null);
}

function toggleSwitch() {
  if (isDisabled.value) return;
  emit('update:modelValue', !switchChecked.value);
}

function pickRate(step: number) {
  if (isDisabled.value) return;
  emit('update:modelValue', rateValue.value === step ? 0 : step);
}
</script>

<template>
  <div class="start-form-field" :class="{ 'is-error': !!error }">
    <component
      :is="isLabelledInput ? 'label' : 'span'"
      class="start-form-field__label"
      :for="isLabelledInput ? inputId : undefined"
    >
      {{ node.title }}
      <span
        v-if="node.required"
        class="start-form-field__required"
        aria-hidden="true"
        >*</span
      >
    </component>

    <Field
      v-if="isTextLike"
      :autosize="node.control === 'textarea'"
      :disabled="isDisabled"
      :id="inputId"
      :maxlength="node.max"
      :placeholder="node.placeholder"
      :rows="node.control === 'textarea' ? 3 : undefined"
      :type="
        node.control === 'textarea'
          ? 'textarea'
          : node.control === 'password'
            ? 'password'
            : 'text'
      "
      :model-value="textValue"
      @update:model-value="emit('update:modelValue', $event)"
    />
    <Field
      v-else-if="isNumber"
      :disabled="isDisabled"
      :id="inputId"
      :max="node.max"
      :min="node.min"
      :placeholder="node.placeholder"
      type="number"
      :model-value="numberText"
      @update:model-value="onNumber"
    />
    <StartFormOptionField
      v-else-if="isOption"
      :disabled="disabled"
      :model-value="modelValue"
      :node="node"
      @update:model-value="emit('update:modelValue', $event)"
    />
    <StartFormDateField
      v-else-if="isDate"
      :disabled="disabled"
      :model-value="modelValue"
      :node="node"
      @update:model-value="emit('update:modelValue', $event)"
    />
    <button
      v-else-if="isSwitch"
      :aria-checked="switchChecked"
      :aria-label="node.title"
      class="start-form-field__switch"
      :class="{ 'is-on': switchChecked }"
      :disabled="isDisabled"
      role="switch"
      type="button"
      @click="toggleSwitch"
    >
      <span class="start-form-field__switch-thumb" />
    </button>
    <input
      v-else-if="isSlider"
      class="start-form-field__slider"
      :disabled="isDisabled"
      :id="inputId"
      :max="node.max"
      :min="node.min"
      :step="node.step ?? 1"
      type="range"
      :value="sliderValue"
      @input="onRange"
    />
    <div
      v-else-if="isRate"
      class="start-form-field__rate"
      :aria-label="node.title"
      role="group"
    >
      <button
        v-for="step in rateSteps"
        :key="step"
        :aria-label="
          t('pages.app.start.form.rateAria', {
            step,
            title: node.title,
          })
        "
        :aria-pressed="rateValue >= step"
        class="start-form-field__star"
        :class="{ 'is-on': rateValue >= step }"
        :disabled="isDisabled"
        type="button"
        @click="pickRate(step)"
      >
        <Icon :name="rateValue >= step ? 'star' : 'star-o'" size="22" />
      </button>
    </div>
    <StartFormUploadField
      v-else-if="isUpload"
      :disabled="disabled"
      :model-value="modelValue"
      :node="node"
      @update:model-value="emit('update:modelValue', $event)"
    />
    <p v-else-if="isBillCode" class="start-form-field__readonly">
      {{ t('pages.app.start.form.billCodeHint') }}
    </p>
    <p v-else-if="isUnsupported" class="start-form-field__unsupported">
      {{
        node.unsupportedReason ?? t('pages.app.start.unsupported.defaultReason')
      }}
    </p>

    <p v-if="error" class="start-form-field__error" role="alert">{{ error }}</p>
    <p v-else-if="node.info" class="start-form-field__info">{{ node.info }}</p>
  </div>
</template>

<style scoped>
.start-form-field {
  display: flex;
  flex-direction: column;
  gap: var(--mud-space-2);
}

.start-form-field__label {
  font-size: var(--mud-font-size-sm);
  font-weight: var(--mud-font-weight-medium);
  color: var(--mud-color-text-secondary);
}

.start-form-field__required {
  margin-left: 2px;
  color: var(--mud-color-danger);
}

.start-form-field__error {
  margin: 0;
  font-size: var(--mud-font-size-xs);
  line-height: var(--mud-line-height-base);
  color: var(--mud-color-danger);
}

.start-form-field__info {
  margin: 0;
  font-size: var(--mud-font-size-xs);
  line-height: var(--mud-line-height-base);
  color: var(--mud-color-text-tertiary);
}

.start-form-field__readonly,
.start-form-field__unsupported {
  padding: var(--mud-space-3);
  margin: 0;
  font-size: var(--mud-font-size-sm);
  line-height: var(--mud-line-height-base);
  color: var(--mud-color-text-tertiary);
  background: var(--mud-color-surface-sunken);
  border-radius: var(--mud-radius-md);
}

.start-form-field__unsupported {
  color: var(--mud-color-warning-text);
  background: var(--mud-color-warning-soft);
}

.start-form-field__switch {
  position: relative;
  width: 52px;
  min-height: 32px;
  padding: 0;
  background: var(--mud-color-border-strong);
  border: 0;
  border-radius: var(--mud-radius-full);
  transition: background-color var(--mud-duration-fast) var(--mud-ease-standard);
}

.start-form-field__switch.is-on {
  background: var(--mud-color-primary);
}

/* 轨道只有 32px 高，用伪元素把可点热区撑到 44px，视觉尺寸不变 */
.start-form-field__switch::before {
  position: absolute;
  inset: -6px -4px;
  content: '';
}

.start-form-field__switch-thumb {
  position: absolute;
  top: 3px;
  left: 3px;
  width: 26px;
  height: 26px;
  background: var(--mud-color-surface);
  border-radius: var(--mud-radius-full);
  box-shadow: var(--mud-shadow-sm);
  transition: transform var(--mud-duration-fast) var(--mud-ease-standard);
}

.start-form-field__switch.is-on .start-form-field__switch-thumb {
  transform: translateX(20px);
}

.start-form-field__slider {
  width: 100%;
  min-height: var(--mud-mobile-touch-target);
  accent-color: var(--mud-color-primary);
}

.start-form-field__rate {
  display: flex;
  gap: var(--mud-space-1);
}

.start-form-field__star {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  min-width: var(--mud-mobile-touch-target);
  min-height: var(--mud-mobile-touch-target);
  color: var(--mud-color-text-disabled);
  background: none;
  border: 0;
}

.start-form-field__star.is-on {
  color: var(--mud-color-warning);
}
</style>
