import type { MenuRecordRaw } from '@mud/stores';

import type { ComputedRef, Ref } from 'vue';

import { computed, ref, watch } from 'vue';
import { useRoute } from 'vue-router';

import { usePreferences } from '@mud/core/preferences';

import { useShell } from '../../../context';
import { findRootMenuByPath } from './find-menu-by-path';
import { useNavigation } from './use-navigation';

interface LayoutMenuController {
  extraActiveMenu: Ref<string>;
  extraMenus: Ref<MenuRecordRaw[]>;
  handleDefaultSelect: (menu: MenuRecordRaw, rootMenu?: MenuRecordRaw) => void;
  handleMenuMouseEnter: (menu: MenuRecordRaw) => void;
  handleMenuOpen: (key: string, parentsPath: string[]) => void;
  handleMenuSelect: (key: string, mode?: string) => void;
  handleMixedMenuSelect: (menu: MenuRecordRaw) => Promise<void>;
  handleSideMouseLeave: () => void;
  headerActive: ComputedRef<string>;
  headerMenus: ComputedRef<MenuRecordRaw[]>;
  mixHeaderMenus: ComputedRef<MenuRecordRaw[]>;
  sidebarActive: ComputedRef<string>;
  sidebarExtraVisible: Ref<boolean>;
  sidebarMenus: ComputedRef<MenuRecordRaw[]>;
  sidebarVisible: ComputedRef<boolean>;
}

/**
 * 基础布局的菜单状态机（混合菜单 + 侧边扩展菜单）。
 *
 * 两份菜单共享同一份顶级菜单下最后激活子菜单映射与路由推导结果，避免各自 watch 漂移。
 */
function useLayoutMenu(): LayoutMenuController {
  const { useAccessStore } = useShell();
  const { navigation, willOpenedByWindow } = useNavigation();
  const accessStore = useAccessStore();
  const route = useRoute();
  const { isHeaderMixedNav, isMixedNav, isMobile, preferences } =
    usePreferences();

  const menus = computed(() => accessStore.accessMenus);
  /** 侧边二级菜单（头部顶级菜单切分后的当前分组） */
  const splitSideMenus = ref<MenuRecordRaw[]>([]);
  const rootMenuPath = ref('');
  const extraRootMenus = ref<MenuRecordRaw[]>([]);
  const extraMenus = ref<MenuRecordRaw[]>([]);
  const sidebarExtraVisible = ref(false);
  const extraActiveMenu = ref('');
  /** 顶级菜单路径 -> 该菜单下最后激活的子菜单路径，混合菜单与扩展菜单共用 */
  const defaultSubMap = new Map<string, string>();

  const needSplit = computed(
    () =>
      !isMobile.value &&
      ((preferences.navigation.split && isMixedNav.value) ||
        isHeaderMixedNav.value),
  );

  const parentLevel = computed(() =>
    preferences.app.layout === 'header-mixed-nav' ? 1 : 0,
  );

  const sidebarVisible = computed(() => {
    const enableSidebar = preferences.sidebar.enable;
    if (needSplit.value) {
      return enableSidebar && splitSideMenus.value.length > 0;
    }
    return enableSidebar;
  });

  /** 头部菜单：切分模式下只保留顶级入口 */
  const headerMenus = computed(() => {
    if (!needSplit.value) {
      return menus.value;
    }
    return menus.value.map((item) => {
      return {
        ...item,
        children: [],
      };
    });
  });

  /** 侧边菜单：切分模式下显示当前顶级菜单的子级 */
  const sidebarMenus = computed(() => {
    return needSplit.value ? splitSideMenus.value : menus.value;
  });

  const mixHeaderMenus = computed(() => {
    return isHeaderMixedNav.value ? sidebarMenus.value : headerMenus.value;
  });

  /** 侧边菜单激活路径 */
  const sidebarActive = computed(() => {
    return (route?.meta?.activePath as string | undefined) ?? route.path;
  });

  /** 头部菜单激活路径 */
  const headerActive = computed(() => {
    if (!needSplit.value) {
      return (route.meta?.activePath as string | undefined) ?? route.path;
    }
    return rootMenuPath.value;
  });

  const rememberActive = (rootPath: string, currentPath: string) => {
    if (rootPath) {
      defaultSubMap.set(rootPath, currentPath);
    }
  };

  /**
   * 单次路由/布局变化同时推导混合菜单与扩展菜单，替换原先两份重复的 watch。
   * 扩展菜单以 `mixHeaderMenus` 为数据源，与头部菜单保持同一层级视图，避免 header-mixed-nav 多级菜单丢层。
   */
  function recalcMenus() {
    const mixedPath = (route.meta?.activePath ??
      route.meta?.link ??
      route.path) as string;
    if (!willOpenedByWindow(mixedPath)) {
      let { rootMenu } = findRootMenuByPath(menus.value, mixedPath);
      if (!rootMenu) {
        rootMenu = menus.value.find((item) => item.path === mixedPath);
      }
      rootMenuPath.value = rootMenu?.path ?? '';
      splitSideMenus.value = rootMenu?.children ?? [];
      rememberActive(rootMenuPath.value, mixedPath);
    }

    const extraPath = (route.meta?.activePath || route.path) as string;
    const extra = findRootMenuByPath(
      mixHeaderMenus.value,
      extraPath,
      parentLevel.value,
    );
    extraRootMenus.value = extra.rootMenu?.children ?? [];
    extraActiveMenu.value = extra.rootMenuPath ?? extra.findMenu?.path ?? '';
    extraMenus.value = extra.rootMenu?.children ?? [];
    if (extra.rootMenuPath) {
      rememberActive(extra.rootMenuPath, extraPath);
    }
    if (preferences.sidebar.expandOnHover) {
      sidebarExtraVisible.value = extraMenus.value.length > 0;
    }
  }

  watch(
    [
      () => route.path,
      () => route.meta?.activePath,
      () => route.meta?.link,
      () => preferences.app.layout,
    ],
    recalcMenus,
    { immediate: true },
  );

  /** 头部菜单点击 */
  const handleMenuSelect = (key: string, mode?: string) => {
    if (!needSplit.value || mode === 'vertical') {
      void navigation(key);
      return;
    }
    const rootMenu = menus.value.find((item) => item.path === key);
    const childMenus = rootMenu?.children ?? [];

    if (!willOpenedByWindow(key)) {
      rootMenuPath.value = rootMenu?.path ?? '';
      splitSideMenus.value = childMenus;
    }

    if (childMenus.length === 0) {
      void navigation(key);
    } else if (rootMenu && preferences.sidebar.autoActivateChild) {
      void navigation(defaultSubMap.get(rootMenu.path) ?? rootMenu.path);
    }
  };

  /** 侧边菜单展开 */
  const handleMenuOpen = (key: string, parentsPath: string[]) => {
    if (parentsPath.length <= 1 && preferences.sidebar.autoActivateChild) {
      void navigation(defaultSubMap.get(key) ?? key);
    }
  };

  /** 混合菜单选择 */
  const handleMixedMenuSelect = async (menu: MenuRecordRaw) => {
    const childMenus = menu?.children ?? [];
    const hasChildren = childMenus.length > 0;

    if (!willOpenedByWindow(menu.path)) {
      extraMenus.value = childMenus;
      extraActiveMenu.value =
        (menu.parents?.[parentLevel.value] as string | undefined) ?? menu.path;
      sidebarExtraVisible.value = hasChildren;
    }

    if (!hasChildren) {
      await navigation(menu.path);
    } else if (preferences.sidebar.autoActivateChild) {
      await navigation(defaultSubMap.get(menu.path) ?? menu.path);
    }
  };

  /** 混合菜单默认选中（路由初始化回填） */
  const handleDefaultSelect = (
    menu: MenuRecordRaw,
    rootMenu?: MenuRecordRaw,
  ) => {
    extraMenus.value = rootMenu?.children ?? extraRootMenus.value;
    extraActiveMenu.value =
      (menu.parents?.[parentLevel.value] as string | undefined) ?? menu.path;

    if (preferences.sidebar.expandOnHover) {
      sidebarExtraVisible.value = extraMenus.value.length > 0;
    }
  };

  /** 侧边菜单鼠标移出 */
  const handleSideMouseLeave = () => {
    if (preferences.sidebar.expandOnHover) {
      return;
    }
    const {
      findMenu,
      rootMenu,
      rootMenuPath: rootPath,
    } = findRootMenuByPath(mixHeaderMenus.value, route.path);
    extraActiveMenu.value = rootPath ?? findMenu?.path ?? '';
    extraMenus.value = rootMenu?.children ?? [];
  };

  /** 鼠标移入二级菜单项 */
  const handleMenuMouseEnter = (menu: MenuRecordRaw) => {
    if (!preferences.sidebar.expandOnHover) {
      const { findMenu } = findRootMenuByPath(mixHeaderMenus.value, menu.path);
      extraMenus.value = findMenu?.children ?? [];
      extraActiveMenu.value =
        (menu.parents?.[parentLevel.value] as string | undefined) ?? menu.path;
      sidebarExtraVisible.value = extraMenus.value.length > 0;
    }
  };

  return {
    extraActiveMenu,
    extraMenus,
    handleDefaultSelect,
    handleMenuMouseEnter,
    handleMenuOpen,
    handleMenuSelect,
    handleMixedMenuSelect,
    handleSideMouseLeave,
    headerActive,
    headerMenus,
    mixHeaderMenus,
    sidebarActive,
    sidebarExtraVisible,
    sidebarMenus,
    sidebarVisible,
  };
}

export { useLayoutMenu };
