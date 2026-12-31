<script lang="ts" setup>
import type { RouteLocationNormalized } from 'vue-router';

import { computed, reactive } from 'vue';
import { useRoute } from 'vue-router';

import { usePreferences } from '@mud/core/preferences';
import { VbenSpinner } from '@mud/ui/adapter';

import { useShell } from '../../context';

defineOptions({ name: 'IFrameRouterView' });

const { preferences } = usePreferences();
const { useTabbarStore } = useShell();
/** 按 tab 唯一的 fullPath 记录加载态，避免标签关闭/重排后下标错位 */
const spinningMap = reactive<Record<string, boolean>>({});
const tabbarStore = useTabbarStore();
const route = useRoute();

const enableTabbar = computed(() => preferences.tabbar.enable);

const iframeRoutes = computed(() => {
  if (!enableTabbar.value) {
    return route.meta.iframeSrc ? [route] : [];
  }
  return tabbarStore.getTabs.filter((tab) => !!tab.meta?.iframeSrc);
});

const tabNames = computed(
  () => new Set(iframeRoutes.value.map((item) => item.name as string)),
);

const showIframe = computed(() => iframeRoutes.value.length > 0);

function routeShow(tabItem: RouteLocationNormalized) {
  return tabItem.name === route.name;
}

function canRender(tabItem: RouteLocationNormalized) {
  const { meta, name } = tabItem;

  if (!name || !tabbarStore.renderRouteView) {
    return false;
  }

  if (!enableTabbar.value) {
    return routeShow(tabItem);
  }

  // 跟随 keepAlive 状态,与其他tab页保持一致
  if (
    !meta?.keepAlive &&
    tabNames.value.has(name as string) &&
    name !== route.name
  ) {
    return false;
  }
  return tabbarStore.getTabs.some((tab) => tab.name === name);
}

function hideLoading(key: string) {
  spinningMap[key] = false;
}

function showSpinning(key: string) {
  const curSpinning = spinningMap[key];
  // 首次加载时显示loading
  return curSpinning === undefined ? true : curSpinning;
}
</script>
<template>
  <template v-if="showIframe">
    <template v-for="item in iframeRoutes" :key="item.fullPath">
      <div
        v-if="canRender(item)"
        v-show="routeShow(item)"
        class="relative size-full"
      >
        <VbenSpinner :spinning="showSpinning(item.fullPath)" />
        <iframe
          :src="item.meta.iframeSrc as string"
          class="size-full"
          referrerpolicy="no-referrer"
          sandbox="allow-forms allow-popups allow-popups-to-escape-sandbox allow-same-origin allow-scripts"
          @load="hideLoading(item.fullPath)"
        ></iframe>
      </div>
    </template>
  </template>
</template>
