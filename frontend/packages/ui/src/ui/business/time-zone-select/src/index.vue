<!--
  时区选择器（公共组件）：
  - 选项来自浏览器 Intl 的 IANA 列表，文案含本地化简名与当前 UTC 偏移，支持按名称/偏移/简名搜索；
  - 值为 IANA 标识，清空表示「跟随系统默认」（后端 Display:TimeZone）；
  - 默认值不在此处兜底，由调用方用 getRuntimeTimeZone() 初始化，避免隐式改写表单值。
-->
<script setup lang="ts">
import type { SelectProps } from 'antdv-next';

import { computed } from 'vue';

import { useMudI18n } from '@mud/ui/locales';
import { Select } from 'antdv-next';

import {
  getRuntimeTimeZone,
  getTimeZoneLabel,
  getTimeZoneOptions,
} from './time-zone';

defineOptions({ name: 'TimeZoneSelect' });

const props = withDefaults(
  defineProps<{
    /** 是否允许清空（清空=跟随系统默认时区） */
    allowClear?: boolean;
    disabled?: boolean;
    /** IANA 时区标识，空表示跟随系统默认 */
    modelValue?: string;
    placeholder?: string;
  }>(),
  {
    allowClear: true,
    disabled: false,
    modelValue: '',
    placeholder: '',
  },
);

const emit = defineEmits<{
  'update:modelValue': [value: string];
}>();

const { t } = useMudI18n();

const placeholderText = computed(
  () => props.placeholder || t('ui.timeZoneSelect.placeholder'),
);

const options = computed<SelectProps['options']>(() => {
  const runtimeTimeZone = getRuntimeTimeZone();
  const all = getTimeZoneOptions(t);
  const groups: NonNullable<SelectProps['options']> = [
    {
      label: t('ui.timeZoneSelect.runtime'),
      options: all.filter((item) => item.value === runtimeTimeZone),
    },
    {
      label: t('ui.timeZoneSelect.all'),
      options: all.filter((item) => item.value !== runtimeTimeZone),
    },
  ];
  // 存量值可能不在 IANA 清单内（历史数据/自定义时区），补到最前保证回显
  const current = props.modelValue;
  if (current && !all.some((item) => item.value === current)) {
    groups.unshift({
      label: t('ui.timeZoneSelect.current'),
      options: [{ label: getTimeZoneLabel(current, t), value: current }],
    });
  }
  return groups.filter((group) => (group.options?.length ?? 0) > 0);
});

function handleChange(value?: SelectProps['value']) {
  emit('update:modelValue', typeof value === 'string' ? value : '');
}
</script>

<template>
  <Select
    class="w-full"
    option-filter-prop="label"
    show-search
    :allow-clear="allowClear"
    :disabled="disabled"
    :list-height="320"
    :options="options"
    :placeholder="placeholderText"
    :value="modelValue || undefined"
    @update:value="handleChange"
  />
</template>
