<script setup lang="ts">
import type { RadioChangeEvent } from 'antdv-next';

import { computed } from 'vue';

import { tagSelectOptions } from '@/components/dict';
import { brandTokens } from '@mud/styles/theme';
import { useI18n } from '@mud/ui/locales';
import { ColorPicker, RadioGroup, Select } from 'antdv-next';

/**
 * 需要禁止透传
 * 不禁止会有奇怪的bug 会绑定到selectType上
 * TODO: 未知原因 有待研究
 */
defineOptions({ inheritAttrs: false });

defineEmits<{ deselect: [] }>();

const { t } = useI18n() as unknown as { t: (key: string) => string };

const options = [
  { label: 'pages.system.dict.data.defaultColor', value: 'default' },
  { label: 'pages.system.dict.data.customColor', value: 'custom' },
] as const;

/**
 * 主要是加了const报错
 */
const computedOptions = computed(
  () =>
    options.map((item) => ({
      ...item,
      label: t(item.label),
    })) as unknown as { label: string; value: string }[],
);

type SelectType = (typeof options)[number]['value'];

const selectType = defineModel<SelectType>('selectType', {
  default: 'default',
});

/**
 * color必须为hex颜色或者undefined
 */
const color = defineModel<string | undefined>('value', {
  default: undefined,
});

function handleSelectTypeChange(e: RadioChangeEvent) {
  // 必须给默认hex颜色 不能为空字符串
  color.value = e.target.value === 'custom' ? brandTokens.primary : undefined;
}
</script>

<template>
  <div class="flex flex-1 items-center gap-[6px]">
    <RadioGroup
      v-model:value="selectType"
      :options="computedOptions"
      button-style="solid"
      option-type="button"
      @change="handleSelectTypeChange"
    />
    <Select
      v-if="selectType === 'default'"
      v-model:value="color"
      :allow-clear="true"
      :options="tagSelectOptions(t)"
      class="flex-1"
      :placeholder="$t('pages.system.dict.data.stylePlaceholder')"
      @deselect="$emit('deselect')"
    />

    <ColorPicker
      v-if="selectType === 'custom'"
      v-model:value="color"
      show-text
    />
  </div>
</template>
