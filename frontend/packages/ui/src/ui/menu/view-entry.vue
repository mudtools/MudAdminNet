<script setup lang="ts">
import type { MenuRecordRaw } from '@mud/stores';

import { MenuItem } from 'antdv-next';

import SubMenu from './sub-menu.vue';

interface ViewEntry {
  key: string;
  label?: string;
  menu?: MenuRecordRaw;
  type: 'cap' | 'item';
}

defineOptions({
  name: 'MenuViewEntry',
});

defineProps<{ entry: ViewEntry }>();
</script>

<template>
  <!-- 分组标题：禁用菜单项，仅作视觉分隔 -->
  <MenuItem v-if="entry.type === 'cap'" class="mud-side-cap" disabled>
    {{ entry.label }}
  </MenuItem>
  <SubMenu v-else-if="entry.menu" :menu="entry.menu" />
</template>
