<script setup lang="ts">
import { computed, onMounted, watch } from 'vue';
import { useRoute } from 'vue-router';

import { Tabbar, TabbarItem } from '@/adapters/mobile-ui';
import { useAppName } from '@/composables/use-app-name';
import { useRuntime } from '@/utils/inject';
import { loadBrandSettings } from '@mud/core/branding';

const route = useRoute();
const runtime = useRuntime();
const appName = useAppName();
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

// 登录后按系统参数覆盖品牌名（读取失败时保持构建期默认值）
onMounted(() => {
  void loadBrandSettings((key) =>
    runtime.http.get<string>(`/system/config/configKey/${key}`),
  );
});

watch(
  [() => route.meta.title, appName],
  ([title]) => {
    document.title = title
      ? `${String(title)} - ${appName.value}`
      : appName.value;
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
  background: var(--mud-color-background);
}

.mobile-content {
  min-height: 100vh;
  padding-bottom: calc(58px + env(safe-area-inset-bottom));
}
</style>
