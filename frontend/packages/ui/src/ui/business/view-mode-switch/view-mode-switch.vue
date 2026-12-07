<script setup lang="ts">
import type { DualViewMode } from '../../grid/use-dual-view-list';

import { computed, h } from 'vue';

import { AppstoreOutlined, BarsOutlined } from '@antdv-next/icons';
import { useI18n } from '@mud/ui/locales';
import { Segmented } from 'antdv-next';

defineOptions({ name: 'ViewModeSwitch' });

const model = defineModel<DualViewMode>({ default: 'card' });

const { t } = useI18n() as unknown as {
  t: (key: string) => string;
};

const options = computed(() => [
  {
    icon: h(AppstoreOutlined),
    label: t('pages.common.viewCard'),
    value: 'card',
  },
  {
    icon: h(BarsOutlined),
    label: t('pages.common.viewList'),
    value: 'table',
  },
]);
</script>

<template>
  <Segmented v-model:value="model" class="shrink-0" :options="options" />
</template>
