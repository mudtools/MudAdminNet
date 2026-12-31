<script setup lang="tsx">
import { computed } from 'vue';

import { useMudI18n } from '@mud/ui/locales';
import { Tag } from 'antdv-next';

defineOptions({ name: 'OptionsTag' });

const props = defineProps<{
  options: { color?: string; label: string; value: number | string }[];
  value: number | string;
}>();

const { t } = useMudI18n();

const found = computed(() =>
  props.options.find((item) => item.value === props.value),
);
</script>

<template>
  <Tag v-if="found" :color="found.color">{{ found.label }}</Tag>
  <span v-else>{{ t('ui.optionsTag.unknown') }}</span>
</template>
