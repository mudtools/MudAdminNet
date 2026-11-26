<script setup lang="ts">
import type { MobileNavBarProps } from '../types';

import { NavBar as VanNavBar } from 'vant/es/nav-bar';

const props = withDefaults(defineProps<MobileNavBarProps>(), {
  leftArrow: true,
  fixed: false,
  border: true,
  placeholder: false,
  safeAreaInsetTop: true,
  backable: true,
});

const emit = defineEmits<{
  clickLeft: [];
  clickRight: [];
}>();

function handleClickLeft() {
  emit('clickLeft');
  if (
    props.backable &&
    typeof window !== 'undefined' &&
    window.history.length > 1
  ) {
    window.history.back();
  }
}
</script>

<template>
  <VanNavBar
    class="mud-mobile-navbar"
    :title="title"
    :fixed="fixed"
    :border="border"
    :z-index="zIndex"
    :placeholder="placeholder"
    :left-arrow="leftArrow"
    :left-text="leftText"
    :right-text="rightText"
    :left-disabled="leftDisabled"
    :right-disabled="rightDisabled"
    :safe-area-inset-top="safeAreaInsetTop"
    @click-left="handleClickLeft"
    @click-right="emit('clickRight')"
  >
    <template v-if="$slots.title" #title>
      <slot name="title" />
    </template>
    <template v-if="$slots.left" #left>
      <slot name="left" />
    </template>
    <template v-if="$slots.right" #right>
      <slot name="right" />
    </template>
  </VanNavBar>
</template>
