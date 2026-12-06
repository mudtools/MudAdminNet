<script setup lang="ts">
import type { AiModelType } from '@/api/ai/model/model';

import { computed } from 'vue';

import { useI18n } from '@mud/ui/locales';
import { Tag } from 'antdv-next';

import AiModelTypeIcon from './ai-model-type-icon.vue';
import { aiModelTypeLabelKey, aiModelTypeMeta } from './model-type';

const props = withDefaults(
  defineProps<{
    label?: string;
    size?: 'default' | 'small';
    tag?: boolean;
    type?: AiModelType;
  }>(),
  { label: '', size: 'default', tag: false, type: 'Chat' },
);

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, number | string>) => string;
};

const meta = computed(() => aiModelTypeMeta(props.type));
const text = computed(() => props.label || t(aiModelTypeLabelKey(props.type)));
</script>

<template>
  <Tag v-if="tag" class="inline-flex items-center gap-1" :color="meta.color">
    <AiModelTypeIcon :size="size" :type="type" />
    <span class="truncate" :title="text">{{ text }}</span>
  </Tag>
  <span v-else class="inline-flex min-w-0 items-center gap-2">
    <AiModelTypeIcon :size="size" :type="type" />
    <span class="truncate" :title="text">{{ text }}</span>
  </span>
</template>
