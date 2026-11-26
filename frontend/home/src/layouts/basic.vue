<script setup lang="ts">
import { computed, onBeforeUnmount, watch } from 'vue';
import { useRouter } from 'vue-router';

import { preferences } from '@/core/preferences';
import { runtime } from '@/runtime';
import { createPushSync } from '@/services/push-sync';
import { useAccessStore, useAuthStore, useUserStore } from '@/stores';
import { Button, message, notification, Space } from 'antdv-next';

import { ShellBasicLayout } from './shell';

const accessStore = useAccessStore();
const authStore = useAuthStore();
const userStore = useUserStore();
const router = useRouter();
const displayName = computed(
  () => userStore.userInfo?.realName || userStore.userInfo?.username || '用户',
);
const pushSync = createPushSync({
  isOnline: () => navigator.onLine,
  onExpire: () => authStore.clearExpiredSession(),
  onKicked: () => {
    message.warning(
      '当前连接已被其他设备替换，已停止本页实时推送；站内信仍可使用。',
    );
  },
  onMessage: (payload) => {
    notification.info({
      description: payload.message,
      duration: 4,
      title: payload.title || '收到新消息',
    });
  },
  runtime,
});

const stopTokenWatch = watch(
  () => accessStore.accessToken,
  () => pushSync.start(),
  { immediate: true },
);

onBeforeUnmount(() => {
  stopTokenWatch();
  pushSync.destroy();
});

async function handleLogout() {
  await authStore.signOut(false);
}
</script>

<template>
  <ShellBasicLayout @clear-preferences-and-logout="handleLogout">
    <template #user-dropdown>
      <Space align="center">
        <span class="text-sm">{{ displayName }}</span>
        <Button type="link" @click="router.push('/profile')">个人中心</Button>
        <Button type="link" danger @click="handleLogout">退出登录</Button>
      </Space>
    </template>
    <template #logo-text>
      <span class="hidden sm:inline">{{ preferences.app.name }}</span>
    </template>
  </ShellBasicLayout>
</template>
