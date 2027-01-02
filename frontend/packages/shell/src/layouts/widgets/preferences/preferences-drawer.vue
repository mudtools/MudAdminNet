<script setup lang="ts">
import type { CustomPreferencesRecord } from '@mud/core/preferences';
import type { SegmentedItem } from '@mud/ui/adapter';
import type { SupportedLanguagesType } from '@mud/ui/locales';

import { computed, ref } from 'vue';

import { usePreferenceManager, usePreferences } from '@mud/core/preferences';
import { VbenButton, VbenIconButton, VbenSegmented } from '@mud/ui/adapter';
import { LogOut, Pin, PinOff, RotateCw } from '@mud/ui/icons';
import { useI18n, useLocaleRuntime } from '@mud/ui/locales';
import { useVbenDrawer } from '@mud/ui/popup';

import {
  Animation,
  Block,
  Breadcrumb,
  ColorMode,
  Content,
  Custom,
  General,
  Header,
  Layout,
  Navigation,
  Sidebar,
  Tabbar,
  Theme,
  ThemeColor,
  UiStyle,
  Widget,
} from './blocks';
import { createPreferenceBinder } from './preferences-binding';

const emit = defineEmits<{ clearPreferencesAndLogout: [] }>();

const {
  customPreferences,
  diffCustomPreference,
  diffPreference,
  isFullContent,
  isHeaderNav,
  isHeaderSidebarNav,
  isMixedNav,
  preferencesExtension,
  isSideMixedNav,
  isSideMode,
  isSideNav,
  preferences,
  updatePreferences,
} = usePreferences();

const { t: $t } = useI18n();
const { loadLocaleMessages } = useLocaleRuntime();
const { clearCache, resetPreferences, updateCustomPreferences } =
  usePreferenceManager();

/**
 * 生成单个偏好字段的双向绑定：读取统一取当前偏好，写入走 updatePreferences 增量补丁，
 * 模板继续使用与字段语义一致的 v-model 名称，不再依赖反射 props/v-on。
 */
const bindPreference = createPreferenceBinder(preferences, updatePreferences);

const appLocale = computed<SupportedLanguagesType>({
  get: () => preferences.app.locale,
  set: (locale) => {
    updatePreferences({ app: { locale } });
    void loadLocaleMessages(locale).catch((error) => {
      console.error('Failed to load locale messages', error);
    });
  },
});
const appDynamicTitle = bindPreference('app', 'dynamicTitle');
const appLayout = bindPreference('app', 'layout');
const appColorGrayMode = bindPreference('app', 'colorGrayMode');
const appColorWeakMode = bindPreference('app', 'colorWeakMode');
const appContentCompact = bindPreference('app', 'contentCompact');
const appWatermark = bindPreference('app', 'watermark');
const appWatermarkContent = bindPreference('app', 'watermarkContent');
const appEnableCheckUpdates = bindPreference('app', 'enableCheckUpdates');
const appEnableStickyPreferencesNavigationBar = bindPreference(
  'app',
  'enableStickyPreferencesNavigationBar',
);
const appPreferencesButtonPosition = bindPreference(
  'app',
  'preferencesButtonPosition',
);

const transitionProgress = bindPreference('transition', 'progress');
const transitionName = bindPreference('transition', 'name');
const transitionLoading = bindPreference('transition', 'loading');
const transitionEnable = bindPreference('transition', 'enable');

const themeColorError = bindPreference('theme', 'colorError');
const themeColorPrimary = bindPreference('theme', 'colorPrimary');
const themeColorSuccess = bindPreference('theme', 'colorSuccess');
const themeColorWarning = bindPreference('theme', 'colorWarning');
const themeMode = bindPreference('theme', 'mode');
const themeSemiDarkSidebar = bindPreference('theme', 'semiDarkSidebar');
const themeSemiDarkSidebarSub = bindPreference('theme', 'semiDarkSidebarSub');
const themeUiStyle = bindPreference('theme', 'uiStyle');

const sidebarEnable = bindPreference('sidebar', 'enable');
const sidebarWidth = bindPreference('sidebar', 'width');
const sidebarCollapsed = bindPreference('sidebar', 'collapsed');
const sidebarAutoActivateChild = bindPreference('sidebar', 'autoActivateChild');
const sidebarExpandOnHover = bindPreference('sidebar', 'expandOnHover');
const sidebarCollapsedButton = bindPreference('sidebar', 'collapsedButton');
const sidebarFixedButton = bindPreference('sidebar', 'fixedButton');
const headerEnable = bindPreference('header', 'enable');
const headerMode = bindPreference('header', 'mode');

const breadcrumbEnable = bindPreference('breadcrumb', 'enable');
const breadcrumbShowIcon = bindPreference('breadcrumb', 'showIcon');
const breadcrumbShowHome = bindPreference('breadcrumb', 'showHome');
const breadcrumbHideOnlyOne = bindPreference('breadcrumb', 'hideOnlyOne');

const tabbarEnable = bindPreference('tabbar', 'enable');
const tabbarShowIcon = bindPreference('tabbar', 'showIcon');
const tabbarShowMore = bindPreference('tabbar', 'showMore');
const tabbarShowMaximize = bindPreference('tabbar', 'showMaximize');
const tabbarPersist = bindPreference('tabbar', 'persist');
const tabbarVisitHistory = bindPreference('tabbar', 'visitHistory');
const tabbarDraggable = bindPreference('tabbar', 'draggable');
const tabbarWheelable = bindPreference('tabbar', 'wheelable');
const tabbarMaxCount = bindPreference('tabbar', 'maxCount');
const tabbarMiddleClickToClose = bindPreference('tabbar', 'middleClickToClose');

const navigationSplit = bindPreference('navigation', 'split');
const navigationAccordion = bindPreference('navigation', 'accordion');

const widgetGlobalSearch = bindPreference('widget', 'globalSearch');
const widgetFullscreen = bindPreference('widget', 'fullscreen');
const widgetLanguageToggle = bindPreference('widget', 'languageToggle');
const widgetNotification = bindPreference('widget', 'notification');
const widgetThemeToggle = bindPreference('widget', 'themeToggle');
const widgetSidebarToggle = bindPreference('widget', 'sidebarToggle');
const widgetLockScreen = bindPreference('widget', 'lockScreen');
const widgetRefresh = bindPreference('widget', 'refresh');

const [Drawer] = useVbenDrawer();

const activeTab = ref('appearance');

const customPreferencesTab = computed(() => {
  return preferencesExtension.value;
});

const customTabLabel = computed(() => {
  return customPreferencesTab.value?.tabLabel
    ? $t(customPreferencesTab.value.tabLabel)
    : '';
});

const customTabTitle = computed(() => {
  const title =
    customPreferencesTab.value?.title || customPreferencesTab.value?.tabLabel;
  return title ? $t(title) : '';
});

const mergedDiffPreference = computed(() => {
  const result: Record<string, unknown> = {};

  if (diffPreference.value) {
    Object.assign(result, diffPreference.value);
  }

  if (diffCustomPreference.value) {
    result.custom = diffCustomPreference.value;
  }

  return Object.keys(result).length > 0 ? result : undefined;
});

const showCustomTab = computed(() => {
  return (customPreferencesTab.value?.fields.length ?? 0) > 0;
});

const tabs = computed((): SegmentedItem[] => {
  const items: SegmentedItem[] = [
    {
      label: $t('preferences.appearance'),
      value: 'appearance',
    },
    {
      label: $t('preferences.layout'),
      value: 'layout',
    },
    {
      label: $t('preferences.general'),
      value: 'general',
    },
  ];

  if (showCustomTab.value) {
    items.push({
      label: customTabLabel.value,
      value: 'custom',
    });
  }

  return items;
});

const showBreadcrumbConfig = computed(() => {
  return (
    !isFullContent.value &&
    !isMixedNav.value &&
    !isHeaderNav.value &&
    preferences.header.enable
  );
});

async function handleClearCache() {
  try {
    await resetPreferences();
    await clearCache();
    emit('clearPreferencesAndLogout');
  } catch (error) {
    console.error('Failed to clear preferences', error);
  }
}

async function handleReset() {
  try {
    await resetPreferences();
    await loadLocaleMessages(preferences.app.locale);
  } catch (error) {
    console.error('Failed to reset preferences', error);
  }
}

function handleCustomPreferencesUpdate(updates: CustomPreferencesRecord) {
  updateCustomPreferences(updates);
}
</script>

<template>
  <div>
    <Drawer
      content-class="overflow-x-hidden px-1"
      :title="$t('preferences.title')"
      :classes="{ section: 'mud-prefs-drawer' }"
      :size="300"
    >
      <template #extra>
        <div class="flex items-center">
          <VbenIconButton
            :disabled="!mergedDiffPreference"
            :tooltip="$t('preferences.resetTip')"
            class="relative"
            @click="handleReset"
          >
            <span
              v-if="mergedDiffPreference"
              class="bg-primary absolute top-0.5 right-0.5 size-2 rounded-sm"
            ></span>
            <RotateCw class="size-4" />
          </VbenIconButton>
          <VbenIconButton
            :tooltip="
              appEnableStickyPreferencesNavigationBar
                ? $t('preferences.disableStickyPreferencesNavigationBar')
                : $t('preferences.enableStickyPreferencesNavigationBar')
            "
            class="relative"
            @click="
              () =>
                (appEnableStickyPreferencesNavigationBar =
                  !appEnableStickyPreferencesNavigationBar)
            "
          >
            <PinOff
              v-if="appEnableStickyPreferencesNavigationBar"
              class="size-4"
            />
            <Pin v-else class="size-4" />
          </VbenIconButton>
        </div>
      </template>

      <div>
        <VbenSegmented
          v-model="activeTab"
          :tabs="tabs"
          :class="{
            'sticky-tabs-header': appEnableStickyPreferencesNavigationBar,
          }"
        >
          <template #general>
            <Block :title="$t('preferences.general')">
              <General
                v-model:app-dynamic-title="appDynamicTitle"
                v-model:app-enable-check-updates="appEnableCheckUpdates"
                v-model:app-locale="appLocale"
                v-model:app-watermark="appWatermark"
                v-model:app-watermark-content="appWatermarkContent"
              />
            </Block>

            <Block :title="$t('preferences.animation.title')">
              <Animation
                v-model:transition-enable="transitionEnable"
                v-model:transition-loading="transitionLoading"
                v-model:transition-name="transitionName"
                v-model:transition-progress="transitionProgress"
              />
            </Block>
          </template>
          <template #appearance>
            <Block :title="$t('preferences.theme.title')">
              <Theme
                v-model="themeMode"
                v-model:theme-semi-dark-sidebar="themeSemiDarkSidebar"
                v-model:theme-semi-dark-sidebar-sub="themeSemiDarkSidebarSub"
              />
            </Block>
            <Block :title="$t('preferences.theme.uiStyle.title')">
              <UiStyle v-model:ui-style="themeUiStyle" />
            </Block>
            <Block :title="$t('preferences.theme.colorTitle')">
              <ThemeColor
                v-model="themeColorPrimary"
                :label="$t('preferences.theme.colorPrimary')"
              />
              <ThemeColor
                v-model="themeColorSuccess"
                :label="$t('preferences.theme.colorSuccess')"
              />
              <ThemeColor
                v-model="themeColorWarning"
                :label="$t('preferences.theme.colorWarning')"
              />
              <ThemeColor
                v-model="themeColorError"
                :label="$t('preferences.theme.colorError')"
              />
            </Block>
            <Block :title="$t('preferences.other')">
              <ColorMode
                v-model:app-color-gray-mode="appColorGrayMode"
                v-model:app-color-weak-mode="appColorWeakMode"
              />
            </Block>
          </template>
          <template #layout>
            <Block :title="$t('preferences.layout')">
              <Layout v-model="appLayout" />
            </Block>
            <Block :title="$t('preferences.content')">
              <Content v-model="appContentCompact" />
            </Block>

            <Block :title="$t('preferences.sidebar.title')">
              <Sidebar
                v-model:sidebar-auto-activate-child="sidebarAutoActivateChild"
                v-model:sidebar-collapsed="sidebarCollapsed"
                v-model:sidebar-enable="sidebarEnable"
                v-model:sidebar-expand-on-hover="sidebarExpandOnHover"
                v-model:sidebar-width="sidebarWidth"
                v-model:sidebar-collapsed-button="sidebarCollapsedButton"
                v-model:sidebar-fixed-button="sidebarFixedButton"
                :current-layout="appLayout"
                :disabled="!isSideMode"
              />
            </Block>

            <Block :title="$t('preferences.header.title')">
              <Header
                v-model:header-enable="headerEnable"
                v-model:header-mode="headerMode"
                :disabled="isFullContent"
              />
            </Block>

            <Block :title="$t('preferences.navigationMenu.title')">
              <Navigation
                v-model:navigation-accordion="navigationAccordion"
                v-model:navigation-split="navigationSplit"
                :disabled="isFullContent"
                :disabled-navigation-split="!isMixedNav"
              />
            </Block>

            <Block :title="$t('preferences.breadcrumb.title')">
              <Breadcrumb
                v-model:breadcrumb-enable="breadcrumbEnable"
                v-model:breadcrumb-hide-only-one="breadcrumbHideOnlyOne"
                v-model:breadcrumb-show-home="breadcrumbShowHome"
                v-model:breadcrumb-show-icon="breadcrumbShowIcon"
                :disabled="
                  !showBreadcrumbConfig ||
                  !(isSideNav || isSideMixedNav || isHeaderSidebarNav)
                "
              />
            </Block>
            <Block :title="$t('preferences.tabbar.title')">
              <Tabbar
                v-model:tabbar-draggable="tabbarDraggable"
                v-model:tabbar-enable="tabbarEnable"
                v-model:tabbar-persist="tabbarPersist"
                v-model:tabbar-visit-history="tabbarVisitHistory"
                v-model:tabbar-show-icon="tabbarShowIcon"
                v-model:tabbar-show-maximize="tabbarShowMaximize"
                v-model:tabbar-show-more="tabbarShowMore"
                v-model:tabbar-wheelable="tabbarWheelable"
                v-model:tabbar-max-count="tabbarMaxCount"
                v-model:tabbar-middle-click-to-close="tabbarMiddleClickToClose"
              />
            </Block>
            <Block :title="$t('preferences.widget.title')">
              <Widget
                v-model:app-preferences-button-position="
                  appPreferencesButtonPosition
                "
                v-model:widget-fullscreen="widgetFullscreen"
                v-model:widget-global-search="widgetGlobalSearch"
                v-model:widget-language-toggle="widgetLanguageToggle"
                v-model:widget-lock-screen="widgetLockScreen"
                v-model:widget-notification="widgetNotification"
                v-model:widget-refresh="widgetRefresh"
                v-model:widget-sidebar-toggle="widgetSidebarToggle"
                v-model:widget-theme-toggle="widgetThemeToggle"
              />
            </Block>
          </template>

          <template #custom>
            <Block :title="customTabTitle">
              <Custom
                :fields="customPreferencesTab?.fields || []"
                :values="customPreferences"
                @update="handleCustomPreferencesUpdate"
              />
            </Block>
          </template>
        </VbenSegmented>
      </div>

      <template #footer>
        <div class="flex w-full items-center gap-2">
          <VbenButton
            class="flex-1"
            size="large"
            variant="outline"
            @click="handleReset"
          >
            {{ $t('preferences.resetTitle') }}
          </VbenButton>
          <VbenIconButton
            :tooltip="$t('preferences.clearAndLogout')"
            class="shrink-0"
            @click="handleClearCache"
          >
            <LogOut class="size-4" />
          </VbenIconButton>
        </div>
      </template>
    </Drawer>
  </div>
</template>

<style scoped>
@reference "@mud/styles/design/theme.css";

:deep(.sticky-tabs-header [role='tablist']) {
  @apply sticky -top-3 z-9999;
}
</style>
