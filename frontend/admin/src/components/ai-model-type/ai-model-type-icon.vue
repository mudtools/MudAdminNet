<script setup lang="ts">
import type { AiModelType } from '@/api/ai/model/model';

import { computed } from 'vue';

import { IconifyIcon } from '@mud/ui/icons';

import { aiModelTypeMeta } from './model-type';

const props = withDefaults(
  defineProps<{
    size?: 'default' | 'small';
    type?: AiModelType;
  }>(),
  { size: 'default', type: 'Chat' },
);

const icon = computed(() => aiModelTypeMeta(props.type).icon);
const iconClass = computed(() =>
  props.size === 'small' ? 'size-3.5 shrink-0' : 'size-4 shrink-0',
);
</script>

<template>
  <IconifyIcon :class="iconClass" :icon="icon" />
</template>
