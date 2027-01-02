<script setup lang="ts">
import { computed } from 'vue';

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

const brandInitial = computed(() => props.text.trim().charAt(0) || 'M');
</script>

<template>
  <div :class="theme" class="mud-logo flex h-full items-center">
    <a
      v-bind="$attrs"
      :href="href || undefined"
      class="mud-logo-link flex h-full min-w-0 items-center overflow-hidden transition-all duration-300"
    >
      <span class="mud-brand-mark" aria-hidden="true">{{ brandInitial }}</span>
      <span v-if="!collapsed" class="mud-brand-text">
        <b class="mud-brand-name">{{ text }}</b>
        <small v-if="subtitle" class="mud-brand-sub">{{ subtitle }}</small>
      </span>
    </a>
  </div>
</template>
