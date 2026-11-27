<script setup lang="ts">
import type { Component } from 'vue';

import { computed } from 'vue';

import { useI18n } from '@mud/ui/locales';

import { ContentCompact, ContentWide } from '../../icons';

defineOptions({
  name: 'PreferenceLayoutContent',
});

const { t: $t } = useI18n();

const modelValue = defineModel<string>({ default: 'wide' });

const components: Record<string, Component> = {
  compact: ContentCompact,
  wide: ContentWide,
};

const PRESET = computed(() => [
  {
    name: $t('preferences.wide'),
    type: 'wide',
  },
  {
    name: $t('preferences.compact'),
    type: 'compact',
  },
]);

function activeClass(theme: string): string[] {
  return theme === modelValue.value ? ['outline-box-active'] : [];
}
</script>

<template>
  <div class="flex w-full gap-5">
    <template v-for="theme in PRESET" :key="theme.name">
      <button
        type="button"
        :aria-pressed="modelValue === theme.type"
        class="focus-visible:outline-ring flex min-h-11 w-25 cursor-pointer flex-col border-0 bg-transparent p-0 text-left focus-visible:outline-2 focus-visible:outline-offset-4"
        @click="modelValue = theme.type"
      >
        <div :class="activeClass(theme.type)" class="outline-box flex-center">
          <component :is="components[theme.type]" />
        </div>
        <div class="text-muted-foreground mt-2 text-center text-xs">
          {{ theme.name }}
        </div>
      </button>
    </template>
  </div>
</template>
