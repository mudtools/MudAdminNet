<script lang="ts" setup>
import type { MenuRecordRaw } from '@mud/stores';
import type { MenuProps } from '@mud/ui/menu';

import { computed } from 'vue';
import { useRoute } from 'vue-router';

import { Menu } from '@mud/ui/menu';

import { useNavigation } from './use-navigation';

interface Props extends MenuProps {
  collapse?: boolean;
  menus?: MenuRecordRaw[];
}

withDefaults(defineProps<Props>(), {
  accordion: true,
  menus: () => [],
});

const route = useRoute();
const defaultActive = computed(
  () => (route.meta?.activePath as string | undefined) || route.path,
);
const { navigation } = useNavigation();

async function handleSelect(key: string) {
  await navigation(key);
}
</script>

<template>
  <Menu
    :accordion="accordion"
    :collapse="collapse"
    :default-active="defaultActive"
    :menus="menus"
    :rounded="rounded"
    :theme="theme"
    mode="vertical"
    @select="handleSelect"
  />
</template>
