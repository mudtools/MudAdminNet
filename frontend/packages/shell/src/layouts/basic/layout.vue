<script lang="ts" setup>
import type { MenuRecordRaw } from '@mud/stores';

import type { SetupContext } from 'vue';
import type { RouteLocationNormalizedLoaded } from 'vue-router';

import {
  computed,
  nextTick,
  onMounted,
  onUnmounted,
  useSlots,
  watch,
} from 'vue';
import { useRoute } from 'vue-router';

import { usePreferences } from '@mud/core/preferences';
import { mapTree } from '@mud/foundation';
import { VbenBackTop, VbenLogo } from '@mud/ui/adapter';
import { Minimize2 } from '@mud/ui/icons';
import { VbenAdminLayout } from '@mud/ui/layout';
import { useI18n, useLocaleRuntime } from '@mud/ui/locales';

import { useShell } from '../../context';
import { Breadcrumb, Preferences } from '../widgets';
import { LayoutContent, LayoutContentSpinner } from './content';
import { LayoutHeader } from './header';
import {
  LayoutExtraMenu,
  LayoutMenu,
  LayoutMixedMenu,
  useLayoutMenu,
} from './menu';
import { LayoutTabbar } from './tabbar';

defineOptions({ name: 'BasicLayout' });

const emit = defineEmits<{ clearPreferencesAndLogout: []; clickLogo: [] }>();
const { useAccessStore, useContentMaximize, useRefresh, useTabbarStore } =
  useShell();
const { contentIsMaximize, toggleMaximize } = useContentMaximize();
const { t: $t, locale } = useI18n();
const { i18n } = useLocaleRuntime();

const {
  isDark,
  isHeaderNav,
  isMixedNav,
  isMobile,
  isSideMode,
  isSideMixedNav,
  isHeaderMixedNav,
  isHeaderSidebarNav,
  layout,
  preferences,
  preferencesButtonPosition,
  sidebarCollapsed,
  theme,
  updatePreferences,
} = usePreferences();
const accessStore = useAccessStore();
const { refresh } = useRefresh();

const sidebarTheme = computed(() => {
  const dark = isDark.value || preferences.theme.semiDarkSidebar;
  return dark ? 'dark' : 'light';
});

const sidebarThemeSub = computed(() => {
  const dark = isDark.value || preferences.theme.semiDarkSidebarSub;
  return dark ? 'dark' : 'light';
});

/**
 * 侧边栏 Logo 主标题：从应用全称中剥离端类型后缀，
 * 实现「品牌名 + 端类型」两行展示，避免单行被截断。
 */
const logoTitle = computed(() => {
  const { name, subtitle } = preferences.app;
  if (!subtitle) {
    return name;
  }
  return name.replace(subtitle, '').trim() || name;
});

const headerTheme = computed(() => {
  return isDark.value ? 'dark' : 'light';
});

const logoClass = computed(() => {
  const classes: string[] = [];

  if (isSideMixedNav.value) {
    classes.push('flex-center');
  }

  return classes.join(' ');
});

const isMenuRounded = false;

const logoCollapsed = computed(() => {
  if (isMobile.value && sidebarCollapsed.value) {
    return true;
  }
  if (isHeaderNav.value || isMixedNav.value || isHeaderSidebarNav.value) {
    return false;
  }
  return (
    sidebarCollapsed.value || isSideMixedNav.value || isHeaderMixedNav.value
  );
});

const showHeaderNav = computed(() => {
  return (
    !isMobile.value &&
    (isHeaderNav.value || isMixedNav.value || isHeaderMixedNav.value)
  );
});

const logoTheme = computed(() => {
  const showLogoInHeader =
    !isSideMode.value ||
    isHeaderSidebarNav.value ||
    isMixedNav.value ||
    isMobile.value;
  return showLogoInHeader ? headerTheme.value : sidebarTheme.value;
});

const {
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
} = useLayoutMenu();

/**
 * 翻译菜单名称；结果由 computed 缓存，避免模板每次渲染都重建整棵菜单树。
 * @param menus 原始菜单数据
 * @param deep 是否递归翻译。双列布局的二级及以上会在扩展菜单中重新翻译
 */
function translateMenus(menus: MenuRecordRaw[], deep: boolean = true) {
  void locale.value;
  const translate = (item: MenuRecordRaw) => ({
    ...item,
    name: $t(item.name),
  });
  return deep ? mapTree(menus, translate) : menus.map(translate);
}

const translatedHeaderMenus = computed(() => translateMenus(headerMenus.value));
const translatedSidebarMenus = computed(() =>
  translateMenus(sidebarMenus.value),
);
const translatedMixHeaderMenus = computed(() =>
  translateMenus(mixHeaderMenus.value, false),
);
const translatedExtraMenus = computed(() => translateMenus(extraMenus.value));
const extraPanelTitle = computed(
  () =>
    translatedMixHeaderMenus.value.find(
      (item) => item.path === extraActiveMenu.value,
    )?.name ?? '',
);

function toggleSidebar() {
  updatePreferences({
    sidebar: {
      hidden: !preferences.sidebar.hidden,
    },
  });
}

function clearPreferencesAndLogout() {
  emit('clearPreferencesAndLogout');
}

function clickLogo() {
  emit('clickLogo');
}

function autoCollapseMenuByRouteMeta(route: RouteLocationNormalizedLoaded) {
  // 只在双列模式下生效
  if (
    ['header-mixed-nav', 'sidebar-mixed-nav'].includes(
      preferences.app.layout,
    ) &&
    route.meta &&
    route.meta.hideInMenu
  ) {
    sidebarExtraVisible.value = false;
  }
}

const route = useRoute();

onMounted(() => {
  autoCollapseMenuByRouteMeta(route);
});

watch(
  () => preferences.app.layout,
  async (val) => {
    if (val === 'sidebar-mixed-nav' && preferences.sidebar.hidden) {
      updatePreferences({
        sidebar: {
          hidden: false,
        },
      });
    }
  },
);

const tabbarStore = useTabbarStore();

function refreshAll() {
  tabbarStore.cachedTabs.clear();
  refresh();
}

function exitMaximize() {
  if (!contentIsMaximize.value) {
    return;
  }
  toggleMaximize();
  nextTick(() => window.dispatchEvent(new Event('resize')));
}

/** 弹层打开时 Esc 优先交给弹层处理，不退出内容最大化 */
function hasOpenLayer(): boolean {
  const selectors =
    '.ant-modal-wrap, .ant-drawer-open, .ant-select-dropdown, .ant-dropdown, .ant-picker-dropdown';
  return [...document.querySelectorAll<HTMLElement>(selectors)].some((el) => {
    if (
      el.classList.contains('ant-select-dropdown-hidden') ||
      el.classList.contains('ant-dropdown-hidden') ||
      el.closest('.ant-select-dropdown-hidden')
    ) {
      return false;
    }
    const style = getComputedStyle(el);
    return (
      style.display !== 'none' &&
      style.visibility !== 'hidden' &&
      el.getClientRects().length > 0
    );
  });
}

function handleMaximizeKeydown(event: KeyboardEvent) {
  if (event.key !== 'Escape' || !contentIsMaximize.value || hasOpenLayer()) {
    return;
  }
  event.preventDefault();
  exitMaximize();
}

onMounted(() => window.addEventListener('keydown', handleMaximizeKeydown));
onUnmounted(() => window.removeEventListener('keydown', handleMaximizeKeydown));

// 语言更新后，刷新页面
// i18n.global.locale会在preference.app.locale变更之后才会更新，因此watchpreference.app.locale是不合适的，刷新页面时可能语言配置尚未完全加载完成
watch(() => i18n.global.locale.value, refreshAll, { flush: 'post' });

const slots: SetupContext['slots'] = useSlots();
const headerSlots = computed(() => {
  return Object.keys(slots).filter((key) => key.startsWith('header-'));
});
</script>

<template>
  <VbenAdminLayout
    v-model:sidebar-extra-visible="sidebarExtraVisible"
    :content-compact="preferences.app.contentCompact"
    :content-compact-width="preferences.app.contentCompactWidth"
    :content-padding="preferences.app.contentPadding"
    :content-padding-bottom="preferences.app.contentPaddingBottom"
    :content-padding-left="preferences.app.contentPaddingLeft"
    :content-padding-right="preferences.app.contentPaddingRight"
    :content-padding-top="preferences.app.contentPaddingTop"
    :header-height="preferences.header.height"
    :header-hidden="preferences.header.hidden"
    :header-mode="preferences.header.mode"
    :header-theme="headerTheme"
    :header-toggle-sidebar-button="preferences.widget.sidebarToggle"
    :header-visible="preferences.header.enable"
    :is-mobile="preferences.app.isMobile"
    :layout="layout"
    :sidebar-collapse="preferences.sidebar.collapsed"
    :sidebar-enable="sidebarVisible"
    :sidebar-collapsed-button="preferences.sidebar.collapsedButton"
    :sidebar-fixed-button="preferences.sidebar.fixedButton"
    :sidebar-expand-on-hover="preferences.sidebar.expandOnHover"
    :sidebar-extra-collapse="preferences.sidebar.extraCollapse"
    :sidebar-extra-collapsed-width="preferences.sidebar.extraCollapsedWidth"
    :sidebar-hidden="preferences.sidebar.hidden"
    :sidebar-mixed-width="preferences.sidebar.mixedWidth"
    :sidebar-theme="sidebarTheme"
    :sidebar-theme-sub="sidebarThemeSub"
    :sidebar-width="preferences.sidebar.width"
    :side-collapse-width="preferences.sidebar.collapseWidth"
    :tabbar-enable="preferences.tabbar.enable && !contentIsMaximize"
    :tabbar-height="preferences.tabbar.height"
    :z-index="preferences.app.zIndex"
    @side-mouse-leave="handleSideMouseLeave"
    @toggle-sidebar="toggleSidebar"
    @update:sidebar-collapse="
      (value: boolean) => updatePreferences({ sidebar: { collapsed: value } })
    "
    @update:sidebar-enable="
      (value: boolean) => updatePreferences({ sidebar: { enable: value } })
    "
    @update:sidebar-expand-on-hover="
      (value: boolean) =>
        updatePreferences({ sidebar: { expandOnHover: value } })
    "
    @update:sidebar-extra-collapse="
      (value: boolean) =>
        updatePreferences({ sidebar: { extraCollapse: value } })
    "
  >
    <!-- logo -->
    <template #logo>
      <VbenLogo
        v-if="preferences.logo.enable"
        :fit="preferences.logo.fit"
        :class="logoClass"
        :collapsed="logoCollapsed"
        :src="preferences.logo.source"
        :src-dark="preferences.logo.sourceDark"
        :subtitle="preferences.app.subtitle"
        :text="logoTitle"
        :theme="logoTheme"
        @click="clickLogo"
      >
        <template v-if="$slots['logo-text']" #text>
          <slot name="logo-text"></slot>
        </template>
      </VbenLogo>
    </template>
    <!-- 头部区域 -->
    <template #header>
      <LayoutHeader
        :theme="theme"
        @clear-preferences-and-logout="clearPreferencesAndLogout"
      >
        <template
          v-if="!showHeaderNav && preferences.breadcrumb.enable"
          #breadcrumb
        >
          <Breadcrumb
            :hide-when-only-one="preferences.breadcrumb.hideOnlyOne"
            :show-home="preferences.breadcrumb.showHome"
            :show-icon="preferences.breadcrumb.showIcon"
          />
        </template>
        <template v-if="showHeaderNav" #menu>
          <LayoutMenu
            :default-active="headerActive"
            :menus="translatedHeaderMenus"
            :rounded="isMenuRounded"
            :theme="headerTheme"
            class="w-full"
            mode="horizontal"
            @select="handleMenuSelect"
          />
        </template>
        <template #user-dropdown>
          <slot name="user-dropdown"></slot>
        </template>
        <template #notification>
          <slot name="notification"></slot>
        </template>
        <template v-for="item in headerSlots" #[item]>
          <slot :name="item"></slot>
        </template>
      </LayoutHeader>
    </template>
    <!-- 侧边菜单区域 -->
    <template #menu>
      <LayoutMenu
        :accordion="preferences.navigation.accordion"
        :collapse="preferences.sidebar.collapsed"
        :default-active="sidebarActive"
        :menus="translatedSidebarMenus"
        :rounded="isMenuRounded"
        :theme="sidebarTheme"
        mode="vertical"
        @open="handleMenuOpen"
        @select="handleMenuSelect"
      />
    </template>
    <template #mixed-menu>
      <LayoutMixedMenu
        :active-path="extraActiveMenu"
        :menus="translatedMixHeaderMenus"
        :rounded="isMenuRounded"
        :theme="sidebarTheme"
        @default-select="handleDefaultSelect"
        @enter="handleMenuMouseEnter"
        @select="handleMixedMenuSelect"
      />
    </template>
    <!-- 侧边额外区域 -->
    <template #side-extra>
      <LayoutExtraMenu
        :accordion="preferences.navigation.accordion"
        :collapse="preferences.sidebar.extraCollapse"
        :menus="translatedExtraMenus"
        :rounded="isMenuRounded"
        :theme="sidebarThemeSub"
      />
    </template>
    <template #side-extra-title>
      <div class="mud-side-extra-title">{{ extraPanelTitle }}</div>
    </template>

    <template #tabbar>
      <LayoutTabbar
        v-if="preferences.tabbar.enable && !contentIsMaximize"
        :show-icon="preferences.tabbar.showIcon"
        :theme="theme"
      />
    </template>

    <!-- 主体内容 -->
    <template #content>
      <LayoutContent />
    </template>

    <template v-if="preferences.transition.loading" #content-overlay>
      <LayoutContentSpinner />
    </template>

    <template #extra>
      <slot name="extra"></slot>
      <!-- <CheckUpdates
        v-if="preferences.app.enableCheckUpdates"
        :check-updates-interval="preferences.app.checkUpdatesInterval"
      /> -->

      <Transition v-if="preferences.widget.lockScreen" name="slide-up">
        <slot v-if="accessStore.isLockScreen" name="lock-screen"></slot>
      </Transition>

      <template v-if="preferencesButtonPosition.fixed">
        <Preferences
          class="fixed top-1/2 right-0 z-100 -translate-y-1/2 transform"
          @clear-preferences-and-logout="clearPreferencesAndLogout"
        />
      </template>
      <VbenBackTop />
    </template>
  </VbenAdminLayout>

  <Teleport to="body">
    <button
      v-if="contentIsMaximize"
      type="button"
      class="mud-tabmax-restore"
      @click="exitMaximize"
    >
      <Minimize2 class="size-3.5" />
      <span>{{ $t('preferences.restoreWindow') }}</span>
      <kbd>Esc</kbd>
    </button>
  </Teleport>
</template>
