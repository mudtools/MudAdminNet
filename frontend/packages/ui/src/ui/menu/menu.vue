<script setup lang="ts">
import type { MenuRecordRaw } from '@mud/stores';

import type { MenuProps } from './types';

import { computed, provide, ref, watch } from 'vue';

import { useMudI18n } from '@mud/ui/locales';
import { Menu } from 'antdv-next';

import { useMenuScroll } from './hooks/use-menu-scroll';
import { menuActivePathKey, menuDepthKey } from './menu-context';
import { buildMenuPathMap } from './utils/menu-path';
import ViewEntry from './view-entry.vue';

interface Props extends MenuProps {
  menus?: MenuRecordRaw[];
}

defineOptions({
  name: 'MenuView',
});

const props = withDefaults(defineProps<Props>(), {
  accordion: true,
  collapse: false,
  defaultActive: '',
  defaultOpeneds: () => [],
  menus: () => [],
  mode: 'vertical',
  rounded: true,
  scrollToActive: false,
  theme: 'dark',
});

const emit = defineEmits<{
  close: [string, string[]];
  open: [string, string[]];
  select: [string, string[]];
}>();

const HORIZONTAL_OVERFLOW_POPUP_CLASS = 'vben-horizontal-menu-overflow-popup';

// 默认定位只配了 adjustX/adjustY：菜单偏高时翻转到底对齐会把顶边推出视口（如 y=-36）。
// 补 shiftX/shiftY 让弹层在翻转后仍被平移回默认视口区域内。
const MENU_BUILTIN_PLACEMENTS = {
  topLeft: {
    points: ['bl', 'tl'],
    overflow: { adjustX: true, adjustY: true, shiftX: true, shiftY: true },
  },
  topRight: {
    points: ['br', 'tr'],
    overflow: { adjustX: true, adjustY: true, shiftX: true, shiftY: true },
  },
  bottomLeft: {
    points: ['tl', 'bl'],
    overflow: { adjustX: true, adjustY: true, shiftX: true, shiftY: true },
  },
  bottomRight: {
    points: ['tr', 'br'],
    overflow: { adjustX: true, adjustY: true, shiftX: true, shiftY: true },
  },
  leftTop: {
    points: ['tr', 'tl'],
    overflow: { adjustX: true, adjustY: true, shiftX: true, shiftY: true },
  },
  leftBottom: {
    points: ['br', 'bl'],
    overflow: { adjustX: true, adjustY: true, shiftX: true, shiftY: true },
  },
  rightTop: {
    points: ['tl', 'tr'],
    overflow: { adjustX: true, adjustY: true, shiftX: true, shiftY: true },
  },
  rightBottom: {
    points: ['bl', 'br'],
    overflow: { adjustX: true, adjustY: true, shiftX: true, shiftY: true },
  },
};

// 激活的菜单项
const selectedKeys = ref<string[]>([props.defaultActive]);

// 展开的菜单项
const openKeys = ref<string[]>(props.collapse ? [] : [...props.defaultOpeneds]);

const controlledOpenKeys = computed(() =>
  props.mode === 'horizontal' ? undefined : openKeys.value,
);

// 提供给子组件的激活路径
provide(
  menuActivePathKey,
  computed(() => selectedKeys.value[0] || ''),
);

// 提供菜单层级深度，供子菜单项区分一级/二级风格样式
provide(menuDepthKey, 0);

// 构建菜单路径映射
const menuPathMap = computed(() => buildMenuPathMap(props.menus));

let i18n: null | { t: (key: string) => string } = null;
try {
  const { t } = useMudI18n();
  i18n = { t };
} catch {
  i18n = null;
}

/**
 * 一级菜单渲染序列：group 变化时插入分组标题占位项（仅垂直侧栏）。
 * 水平菜单若插入禁用分组项，其宽度与占位会污染溢出测量，并被带入「更多」浮层。
 * 分组值 → core 命名空间文案（menu.group.*），缺失键时回退原始值。
 */
const viewEntries = computed<
  {
    key: string;
    label?: string;
    menu?: MenuRecordRaw;
    type: 'cap' | 'item';
  }[]
>(() => {
  const entries: {
    key: string;
    label?: string;
    menu?: MenuRecordRaw;
    type: 'cap' | 'item';
  }[] = [];
  const withGroupCap = props.mode !== 'horizontal';
  let lastGroup = null as null | string;
  for (const menu of props.menus ?? []) {
    const group = menu.group?.trim();
    if (withGroupCap && group && group !== lastGroup) {
      entries.push({
        key: `cap-${group}`,
        label: i18n ? i18n.t(`menu.group.${group}`) : `menu.group.${group}`,
        type: 'cap',
      });
      lastGroup = group;
    }
    entries.push({ key: menu.path || menu.name, menu, type: 'item' });
  }
  return entries;
});

function resolveOpenKeys(keys: string[]) {
  if (!props.accordion) {
    return keys;
  }

  const addedKeys = keys.filter((key) => !openKeys.value.includes(key));
  const latestKey = addedKeys.at(-1);

  if (!latestKey) {
    return keys;
  }

  const keepKeys = new Set([
    ...(menuPathMap.value.get(latestKey) || []),
    latestKey,
  ]);
  return keys.filter((key) => keepKeys.has(key));
}

// antdv-next mode 映射：vertical → inline（保留缩进和展开箭头）
const antdvMode = computed(() =>
  props.mode === 'horizontal' ? 'horizontal' : 'inline',
);

// antdv-next theme 只能为 'dark' | 'light'，'auto' 降级为 'light'
const antdvTheme = computed(() =>
  props.theme === 'auto' ? 'light' : props.theme,
);

// 主题 class（用于 rounded 等自定义）
const menuClass = computed(() => {
  const classes: string[] = [];
  if (props.rounded) {
    classes.push('menu-rounded');
  }
  return classes;
});

const menuPopupContainer = computed(() => {
  if (props.mode !== 'horizontal') {
    return undefined;
  }

  return (node?: HTMLElement) => node?.ownerDocument?.body ?? document.body;
});

const overflowPopupClassName = computed(() =>
  props.mode === 'horizontal' ? HORIZONTAL_OVERFLOW_POPUP_CLASS : undefined,
);

// 监听 collapse 变化，重置 openKeys
watch(
  () => props.collapse,
  (collapsed) => {
    if (collapsed) {
      openKeys.value = [];
    }
  },
  { immediate: true },
);

// 监听 defaultActive 变化
watch(
  () => props.defaultActive,
  (active) => {
    if (active) {
      selectedKeys.value = [active];
      // 折叠态仅渲染图标与浮层，保持 openKeys 为空避免浮层子菜单常驻展开
      if (props.collapse) {
        return;
      }
      // 水平模式下不自动操作 openKeys，避免与用户交互冲突
      if (props.mode === 'horizontal') {
        return;
      }
      // 自动展开父级路径
      const parents = menuPathMap.value.get(active);
      if (parents?.length) {
        openKeys.value = props.accordion
          ? parents
          : [...new Set([...openKeys.value, ...parents])];
      }
    }
  },
  { immediate: true },
);

// 自动滚动到激活项
useMenuScroll(
  computed(() => selectedKeys.value[0]),
  {
    enable: computed(
      () =>
        props.scrollToActive && props.mode === 'vertical' && !props.collapse,
    ),
    delay: 320,
  },
);

// 处理菜单项选择
function handleSelect(info: { key: string; keyPath: string[] }) {
  const parents = menuPathMap.value.get(info.key) || info.keyPath.slice(1);
  emit('select', info.key, parents);
}

// 处理 submenu 展开/关闭，并在手风琴模式下收敛同级展开项
function handleOpenChange(keys: string[]) {
  if (props.mode === 'horizontal') {
    return;
  }

  const nextKeys = resolveOpenKeys(keys);
  const prevKeys = [...openKeys.value];
  const addedKeys = nextKeys.filter((k) => !prevKeys.includes(k));
  const removedKeys = prevKeys.filter((k) => !nextKeys.includes(k));

  // 处理新增展开
  for (const key of addedKeys) {
    const parents = menuPathMap.value.get(key) || [];
    emit('open', key, parents);
  }

  // 处理关闭
  for (const key of removedKeys) {
    const parents = menuPathMap.value.get(key) || [];
    emit('close', key, parents);
  }

  openKeys.value = nextKeys;
}
</script>

<template>
  <Menu
    v-model:selected-keys="selectedKeys"
    :builtin-placements="MENU_BUILTIN_PLACEMENTS"
    :class="menuClass"
    :inline-collapsed="collapse"
    :mode="antdvMode"
    :open-keys="controlledOpenKeys"
    :get-popup-container="menuPopupContainer"
    :overflowed-indicator-popup-class-name="overflowPopupClassName"
    :theme="antdvTheme"
    :trigger-sub-menu-action="
      mode === 'horizontal' || collapse ? 'hover' : 'click'
    "
    @open-change="handleOpenChange"
    @select="handleSelect"
  >
    <ViewEntry v-for="entry in viewEntries" :key="entry.key" :entry="entry" />
  </Menu>
</template>
