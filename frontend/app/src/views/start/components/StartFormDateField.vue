<script setup lang="ts">
import type { StartFormNode } from '@/services/start-form';

import { computed, ref, watch } from 'vue';

import { $t as t } from '@/locales';

/**
 * 日期 / 时间控件：Vant 的 Picker 未纳入端内适配出口，这里用原生 input，
 * 移动端浏览器会直接弹出系统级日期/时间面板，交互成本最低。
 *
 * 提交值与 PC 端保持一致：日期 `YYYY-MM-DD`，时间补齐到 `HH:mm:ss`；
 * 区间必须是长度 2 的字符串数组，任一侧未填时按空值提交，避免服务端把半截区间当成有效值。
 */

const props = defineProps<{
  disabled: boolean;
  modelValue: unknown;
  node: StartFormNode;
}>();

const emit = defineEmits<{ 'update:modelValue': [value: unknown] }>();

const isRange = computed(
  () =>
    props.node.control === 'dateRange' || props.node.control === 'timeRange',
);
const isTime = computed(
  () => props.node.control === 'time' || props.node.control === 'timeRange',
);
const inputType = computed(() => (isTime.value ? 'time' : 'date'));
const inputId = computed(() => `start-form-${props.node.key}`);

const start = ref('');
const end = ref('');
let lastEmittedSignature = '';

function normalize(value: unknown): string {
  if (typeof value !== 'string') return '';
  const text = value.trim();
  if (!text) return '';
  // 原生 time 输入只给到分钟，补齐秒以对齐 PC 端默认 valueFormat。
  return isTime.value && /^\d{2}:\d{2}$/.test(text) ? `${text}:00` : text;
}

function syncFromModel(value: unknown) {
  if (isRange.value) {
    const list = Array.isArray(value) ? value : [];
    start.value = normalize(list[0]);
    end.value = normalize(list[1]);
    return;
  }
  start.value = normalize(value);
}

function emitRange() {
  const next = start.value && end.value ? [start.value, end.value] : [];
  lastEmittedSignature = JSON.stringify(next);
  emit('update:modelValue', next);
}

function emitSingle(value: string) {
  start.value = normalize(value);
  lastEmittedSignature = JSON.stringify(start.value);
  emit('update:modelValue', start.value);
}

watch(
  () => props.modelValue,
  (value) => {
    // 自己刚提交的值不再回灌，否则半截区间会被清空。
    if (JSON.stringify(value ?? null) === lastEmittedSignature) return;
    syncFromModel(value);
  },
  { immediate: true },
);
</script>

<template>
  <div v-if="isRange" class="start-form-date is-range">
    <label class="start-form-date__item">
      <span class="start-form-date__label">
        {{ t('pages.app.start.form.rangeStart') }}
      </span>
      <input
        class="start-form-date__input"
        :disabled="disabled || node.disabled"
        :id="`${inputId}-start`"
        :type="inputType"
        :value="start"
        @input="
          start = ($event.target as HTMLInputElement).value;
          emitRange();
        "
      />
    </label>
    <label class="start-form-date__item">
      <span class="start-form-date__label">
        {{ t('pages.app.start.form.rangeEnd') }}
      </span>
      <input
        class="start-form-date__input"
        :disabled="disabled || node.disabled"
        :id="`${inputId}-end`"
        :type="inputType"
        :value="end"
        @input="
          end = ($event.target as HTMLInputElement).value;
          emitRange();
        "
      />
    </label>
  </div>
  <input
    v-else
    class="start-form-date__input"
    :disabled="disabled || node.disabled"
    :id="inputId"
    :type="inputType"
    :value="start"
    @input="emitSingle(($event.target as HTMLInputElement).value)"
  />
</template>

<style scoped>
.start-form-date.is-range {
  display: grid;
  gap: var(--mud-space-2);
}

.start-form-date__item {
  display: flex;
  gap: var(--mud-space-2);
  align-items: center;
}

.start-form-date__label {
  flex-shrink: 0;
  width: 36px;
  font-size: var(--mud-font-size-sm);
  color: var(--mud-color-text-tertiary);
}

.start-form-date__input {
  flex: 1;
  width: 100%;
  min-height: var(--mud-mobile-touch-target);
  padding: 0 var(--mud-space-3);
  font-size: var(--mud-font-size-medium);
  color: var(--mud-color-text);
  background: var(--mud-color-surface-sunken);
  border: 1px solid transparent;
  border-radius: var(--mud-radius-md);
}

.start-form-date__input:focus-visible {
  outline: none;
  border-color: var(--mud-color-primary);
}

.start-form-date__input:disabled {
  color: var(--mud-color-text-disabled);
}
</style>
