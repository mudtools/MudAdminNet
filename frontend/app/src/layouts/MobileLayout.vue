<script setup lang="ts">
import { computed, watch } from 'vue';
import { useRoute } from 'vue-router';

import { Tabbar, TabbarItem } from '@/adapters/mobile-ui';
import { MOBILE_APP_NAME } from '@mud/core/branding';

const route = useRoute();
const active = computed(() =>
  route.name === 'tasks' || route.name === 'task-detail'
    ? 'tasks'
    : String(route.name ?? ''),
);
const items = [
  { icon: 'home-o', name: 'home', title: '首页', to: { name: 'home' } },
  {
    icon: 'todo-list-o',
    name: 'tasks',
    title: '任务',
    to: { name: 'tasks', params: { kind: 'wait' } },
  },
  { icon: 'chat-o', name: 'messages', title: '消息', to: { name: 'messages' } },
  { icon: 'user-o', name: 'profile', title: '我的', to: { name: 'profile' } },
];

watch(
  () => route.meta.title,
  (title) => {
    document.title = title
      ? `${String(title)} - ${MOBILE_APP_NAME}`
      : MOBILE_APP_NAME;
  },
  { immediate: true },
);
</script>

<template>
  <div class="mobile-layout">
    <main class="mobile-content">
      <RouterView />
    </main>
    <Tabbar v-model:active="active" route safe-area-inset-bottom>
      <TabbarItem
        v-for="item in items"
        :key="item.name"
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
  min-height: 100vh;
  background: #f7f8fa;
}

.mobile-content {
  min-height: 100vh;
  padding-bottom: calc(58px + env(safe-area-inset-bottom));
}
</style>
