<template>
  <VanTabbar
    class="mud-mobile-tabbar"
    :model-value="modelValue"
    :route="route"
    :fixed="fixed"
    :border="border"
    :z-index="zIndex"
    :placeholder="placeholder"
    :active-color="activeColor"
    :inactive-color="inactiveColor"
    :safe-area-inset-bottom="safeAreaInsetBottom ?? undefined"
    :before-change="handleBeforeChange"
    @update:model-value="emit('update:modelValue', $event)"
    @change="emit('change', $event)"
  >
    <VanTabbarItem
      v-for="(item, index) in items"
      :key="item.name"
      :name="item.name"
      :icon="item.icon"
      :dot="item.dot"
      :badge="item.badge"
      :to="item.to"
      :url="item.url"
      :replace="item.replace"
      :disabled="item.disabled"
      @click="emit('itemClick', item, index)"
    >
      {{ item.label }}
    </VanTabbarItem>
  </VanTabbar>
</template>

<script setup lang="ts">
import { Tabbar as VanTabbar } from 'vant/es/tabbar';
import { TabbarItem as VanTabbarItem } from 'vant/es/tabbar-item';
import type {
  MobileTabbarItem,
  MobileTabbarProps,
} from '../types';

const props = withDefaults(
  defineProps<MobileTabbarProps>(),
  {
    route: true,
    fixed: true,
    border: true,
    placeholder: false,
    safeAreaInsetBottom: true,
  },
);

const emit = defineEmits<{
  'update:modelValue': [value: string | number];
  change: [value: string | number];
  itemClick: [item: MobileTabbarItem, index: number];
}>();

async function handleBeforeChange(name: string | number) {
  const item = props.items.find(
    (candidate) => String(candidate.name) === String(name),
  );
  if (!item || item.disabled) return false;
  return props.beforeChange ? props.beforeChange(name) : true;
}
</script>
