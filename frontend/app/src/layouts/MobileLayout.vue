<script lang="ts">
// 品牌参数是会话级常量：至少成功读到一次后不再重复请求，避免每次布局挂载都打两个配置接口
</script>

<script setup lang="ts">
import { computed, onMounted, watch } from 'vue';
import { useRoute } from 'vue-router';

import { Tabbar, TabbarItem } from '@/adapters/mobile-ui';
import { useAppName } from '@/composables/use-app-name';
import { useTabbarBadges } from '@/composables/use-tabbar-badges';
import { $t as t } from '@/locales';
import { useRuntime } from '@/utils/inject';
import { loadBrandSettings } from '@mud/core/branding';
let brandLoaded = false;

const route = useRoute();
const runtime = useRuntime();
const appName = useAppName();
const { badges } = useTabbarBadges();

const cachedViews = ['HomeView', 'TaskListView', 'MessagesView', 'ProfileView'];

// 带底部操作栏的详情页与二级页面隐藏 Tabbar，避免两套底栏叠在同一位置或出现无高亮的导航
const showTabbar = computed(() => !route.meta.hideTabbar);

const items = computed(() => [
  {
    icon: 'home-o',
    name: 'home',
    title: t('pages.app.common.navHome'),
    to: { name: 'home' },
  },
  {
    badge: badges.pending > 0 ? badges.pending : undefined,
    icon: 'todo-list-o',
    name: 'tasks',
    title: t('pages.app.common.navTasks'),
    to: { name: 'tasks', params: { kind: 'wait' } },
  },
  {
    badge: badges.unread > 0 ? badges.unread : undefined,
    icon: 'chat-o',
    name: 'messages',
    title: t('pages.app.common.navMessages'),
    to: { name: 'messages' },
  },
  {
    icon: 'user-o',
    name: 'profile',
    title: t('pages.app.common.navProfile'),
    to: { name: 'profile' },
  },
]);

// 登录后按系统参数覆盖品牌名（读取失败时保持构建期默认值）
onMounted(() => {
  if (brandLoaded) return;
  void loadBrandSettings(async (key) => {
    const value = await runtime.http.get<string>(
      `/system/config/configKey/${key}`,
    );
    brandLoaded = true;
    return value;
  });
});

const pageTitle = computed(() => {
  const title = route.meta.title;
  return title ? `${t(String(title))} - ${appName.value}` : appName.value;
});

watch(
  pageTitle,
  (title) => {
    document.title = title;
  },
  { immediate: true },
);
</script>

<template>
  <div class="mobile-layout">
    <main class="mobile-content" :class="{ 'has-tabbar': showTabbar }">
      <RouterView v-slot="{ Component }">
        <KeepAlive :include="cachedViews">
          <component :is="Component" />
        </KeepAlive>
      </RouterView>
    </main>
    <Tabbar v-if="showTabbar" fixed route safe-area-inset-bottom>
      <TabbarItem
        v-for="item in items"
        :key="item.name"
        :badge="item.badge"
        :icon="item.icon"
        :name="item.name"
        :to="item.to"
      >
        {{ item.title }}
      </TabbarItem>
    </Tabbar>
  </div>
</template>

<style scoped>
.mobile-layout {
  min-height: 100dvh;
  background: var(--mud-color-background);
}

.mobile-content {
  min-height: 100dvh;
}

.mobile-content.has-tabbar {
  padding-bottom: calc(
    var(--mud-mobile-tabbar-height) + env(safe-area-inset-bottom)
  );
}
</style>
