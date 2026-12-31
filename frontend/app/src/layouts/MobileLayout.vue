<script setup lang="ts">
import { computed, watch } from 'vue';
import { useRoute } from 'vue-router';

import { Tabbar, TabbarItem } from '@/adapters/mobile-ui';
import { useAppName } from '@/composables/use-app-name';
import { useBrandSettings } from '@/composables/use-brand-settings';
import { useTabbarBadges } from '@/composables/use-tabbar-badges';
import { $t as t } from '@/locales';

const route = useRoute();
const appName = useAppName();
const { badges } = useTabbarBadges();
useBrandSettings();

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
