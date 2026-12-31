<script setup lang="ts">
import { computed } from 'vue';

import { usePreferences } from '@mud/core/preferences';

import VbenAvatar from './avatar.vue';

interface Props {
  collapsed?: boolean;
  fit?: 'contain' | 'cover' | 'fill' | 'none' | 'scale-down';
  href?: string;
  logoSize?: number;
  shape?: 'circle' | 'square';
  src?: string;
  srcDark?: string;
  subtitle?: string;
  text: string;
  theme?: string;
}

defineOptions({
  name: 'VbenLogo',
  inheritAttrs: false,
});

const props = withDefaults(defineProps<Props>(), {
  collapsed: false,
  fit: 'cover',
  href: '',
  logoSize: 32,
  shape: 'square',
  src: '',
  srcDark: '',
  subtitle: '',
  theme: 'light',
});

const { isDark } = usePreferences();

const logoSrc = computed(() => {
  if (isDark.value && props.srcDark) {
    return props.srcDark;
  }
  return props.src;
});
</script>

<template>
  <div :class="theme" class="flex h-full items-center text-lg">
    <a
      v-bind="$attrs"
      :href="href || undefined"
      class="flex h-full items-center gap-2 overflow-hidden px-3 text-lg leading-normal transition-all duration-500"
    >
      <VbenAvatar
        v-if="logoSrc"
        :alt="text"
        :src="logoSrc"
        :size="logoSize"
        :shape="shape"
        :fit="fit"
        class="relative rounded-none! bg-transparent"
      />
      <template v-if="!collapsed">
        <slot name="text">
          <div
            v-if="subtitle"
            class="flex min-w-0 flex-col justify-center gap-1 leading-none"
          >
            <span
              class="text-foreground w-full truncate text-sm font-semibold tracking-tight"
            >
              {{ text }}
            </span>
            <span
              class="text-muted-foreground bg-muted/60 inline-flex w-fit items-center rounded px-1.5 py-px text-[10px] font-medium tracking-wide"
            >
              {{ subtitle }}
            </span>
          </div>
          <span
            v-else
            class="text-foreground truncate font-semibold text-nowrap"
          >
            {{ text }}
          </span>
        </slot>
      </template>
    </a>
  </div>
</template>
