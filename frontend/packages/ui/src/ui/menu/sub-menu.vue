<script setup lang="ts">
import type { MenuRecordRaw } from '@mud/stores';

import { computed, inject, provide } from 'vue';

import { VbenIcon } from '@mud/ui/adapter';
import { useMudI18n } from '@mud/ui/locales';
import { MenuItem, SubMenu } from 'antdv-next';

import { MenuBadge } from './components';
import { menuActivePathKey, menuDepthKey } from './menu-context';

interface Props {
  /**
   * 菜单项
   */
  menu: MenuRecordRaw;
}

defineOptions({
  name: 'SubMenuUi',
});

const props = withDefaults(defineProps<Props>(), {});

const emit = defineEmits<{
  itemClick: [MenuRecordRaw];
  subMenuClick: [MenuRecordRaw];
}>();

let i18n: null | { t: (key: string) => string } = null;
try {
  const { t } = useMudI18n();
  i18n = { t: (key: string) => t(key) };
} catch {
  i18n = null;
}
const t = (key: string) => (i18n ? i18n.t(key) : key);

// 从 MenuView 注入当前激活路径（缺失时按未选中处理）
const activePath = inject(
  menuActivePathKey,
  computed(() => ''),
);

// 菜单层级深度：MenuView 提供 0，每层子菜单递增，用于区分一级/二级样式
const depth = inject(menuDepthKey, 0);
provide(menuDepthKey, depth + 1);

/** 判断是否有子节点，动态渲染 menu-item/sub-menu-item */
const hasChildren = computed(() => {
  const { menu } = props;
  return (
    Reflect.has(menu, 'children') && !!menu.children && menu.children.length > 0
  );
});

/** 一级菜单模块主题色（对应原型 TILES 色板，菜单图标 → 色板键） */
const MODULE_BY_ICON: Record<string, string> = {
  'ant-design:tool-outlined': 'tool',
  'eos-icons:system-group': 'shield',
  'lucide:activity': 'pulse',
  'lucide:book-open-text': 'book',
  'lucide:bot': 'chat',
  'lucide:clock': 'clock',
  'lucide:info': 'info',
  'lucide:layout-dashboard': 'grid',
  'lucide:sparkles': 'spark',
  'mdi:file-document-outline': 'file',
  'mdi:workflow-outline': 'flow',
  'solar:monitor-camera-outline': 'monitor',
};

function resolveModuleKey(icon: MenuRecordRaw['icon']) {
  return typeof icon === 'string'
    ? (MODULE_BY_ICON[icon.trim().toLowerCase()] ?? 'grid')
    : 'grid';
}

/** 菜单项语义类：mud-mi-top / mud-mi-subg / mud-mi-leaf / mud-mi-deep */
const itemClasses = computed(() => {
  const classes = !hasChildren.value
    ? depth === 0
      ? ['mud-mi', 'mud-mi-leaf']
      : ['mud-mi', 'mud-mi-leaf', 'mud-mi-deep']
    : depth === 0
      ? ['mud-mi', 'mud-mi-top']
      : ['mud-mi', 'mud-mi-subg'];
  if (depth === 0) {
    classes.push(`mud-mc-${resolveModuleKey(props.menu.icon)}`);
  }
  return classes;
});

const computedIcon = computed(() =>
  activePath.value === props.menu.path
    ? props.menu.activeIcon || props.menu.icon
    : props.menu.icon,
);
</script>

<template>
  <!-- 叶子节点：渲染 MenuItem -->
  <MenuItem
    v-if="!hasChildren"
    :key="menu.path"
    :class="itemClasses as any"
    @click="emit('itemClick', menu)"
  >
    <template v-if="computedIcon" #icon>
      <span class="mud-mi-ic">
        <VbenIcon :icon="computedIcon" fallback />
      </span>
    </template>
    <span>{{ t(menu.name) }}</span>
    <template #extra>
      <MenuBadge
        :badge="menu.badge"
        :badge-type="menu.badgeType"
        :badge-variants="menu.badgeVariants"
      />
    </template>
  </MenuItem>

  <!-- 分支节点：渲染 SubMenu -->
  <SubMenu
    v-else
    :key="`${menu.path}_sub`"
    :class="itemClasses as any"
    @click="emit('subMenuClick', menu)"
  >
    <template v-if="computedIcon" #icon>
      <span class="mud-mi-ic">
        <VbenIcon :icon="computedIcon" fallback />
      </span>
    </template>
    <template #title>
      <span>{{ t(menu.name) }}</span>
      <MenuBadge
        :badge="menu.badge"
        :badge-type="menu.badgeType"
        :badge-variants="menu.badgeVariants"
        class="ml-2"
      />
    </template>
    <!-- 递归子菜单 -->
    <template v-for="childItem in menu.children || []" :key="childItem.path">
      <SubMenuUi :menu="childItem" />
    </template>
  </SubMenu>
</template>
