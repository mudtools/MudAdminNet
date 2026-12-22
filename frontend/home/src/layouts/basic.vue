<script setup lang="ts">
import type { NotificationItem } from '@mud/shell/widgets';

import { computed, onBeforeUnmount, onMounted, ref, watch } from 'vue';
import { useRouter } from 'vue-router';

import { BIZ_API_BASE_URL } from '@/config';
import { preferences, updatePreferences } from '@/core/preferences';
import { $t, i18n } from '@/locales';
import { runtime } from '@/runtime';
import { createPushSync } from '@/services/push-sync';
import { useAccessStore, useAuthStore, useUserStore } from '@/stores';
import { MessageOutlined, UserOutlined } from '@antdv-next/icons';
import { getBrandTexts, loadBrandSettings } from '@mud/core/branding';
import { resolveStorageUrl } from '@mud/foundation';
import {
  LanguageToggle,
  LockScreen,
  Notification,
  UserDropdown,
} from '@mud/shell/widgets';
import { useDictStore } from '@mud/stores';
import { Badge, message, notification } from 'antdv-next';
import dayjs from 'dayjs';

import { ShellBasicLayout } from './shell';

const accessStore = useAccessStore();
const authStore = useAuthStore();
const userStore = useUserStore();
const router = useRouter();

const avatar = computed(
  () =>
    resolveStorageUrl(userStore.userInfo?.avatarUrl, BIZ_API_BASE_URL) ||
    preferences.app.defaultAvatar,
);

/** 业务端不建 notify store：把本次会话的实时推送消息作为通知数据源 */
const notifications = ref<NotificationItem[]>([]);
const unreadCount = computed(
  () => notifications.value.filter((item) => !item.isRead).length,
);

const menus = computed(() => [
  {
    handler: () => {
      void router.push('/profile');
    },
    icon: UserOutlined,
    text: $t('pages.home.misc.profile'),
  },
  {
    handler: () => {
      void router.push('/messages');
    },
    icon: MessageOutlined,
    text: $t('pages.home.misc.messages'),
  },
]);

function handleNotificationClick(item: NotificationItem) {
  notifications.value = notifications.value.map((notification) =>
    notification.id === item.id
      ? { ...notification, isRead: true }
      : notification,
  );
  if (item.link) {
    void router.push(item.link).catch(() => {
      message.error($t('pages.home.misc.pageUnavailable'));
    });
    return;
  }
  void router.push('/messages');
}

function markAllNotificationsRead() {
  notifications.value = notifications.value.map((item) => ({
    ...item,
    isRead: true,
  }));
}

const pushSync = createPushSync({
  isOnline: () => navigator.onLine,
  onDictChanged: (types, version) => {
    useDictStore().applyDictChanged(types, version);
  },
  onExpire: () => authStore.clearExpiredSession(),
  onKicked: () => {
    message.warning($t('pages.home.misc.connectionReplaced'));
  },
  onMessage: (payload) => {
    notifications.value = [
      {
        avatar: avatar.value,
        date: dayjs(payload.timestamp).format('MM-DD HH:mm'),
        id: payload.messageId,
        isRead: false,
        link: payload.path,
        message: payload.message,
        title: payload.title || $t('pages.home.misc.newMessage'),
        type: payload.type === 'notice' ? 'notice' : 'system',
      },
      ...notifications.value,
    ].slice(0, 20);
    notification.info({
      description: payload.message,
      duration: 4,
      title: payload.title || $t('pages.home.misc.newMessage'),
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

// 登录后按系统参数覆盖品牌名与端类型（读取失败时保持构建期默认值）
function syncBrandPreferences() {
  const { name, subtitle } = getBrandTexts('biz', (key) => String($t(key)));
  updatePreferences({
    app: { name: `${name} ${subtitle}`, subtitle },
  });
}

onMounted(() => {
  void loadBrandSettings((key) =>
    runtime.http.get<string>(`/system/config/configKey/${key}`),
  ).then(syncBrandPreferences);
});

// 语言切换后默认副标题需同步翻译，自定义平台类型保持不变
watch(() => i18n.global.locale.value, syncBrandPreferences, { flush: 'post' });
</script>

<template>
  <ShellBasicLayout @clear-preferences-and-logout="handleLogout">
    <template #header-right-130>
      <LanguageToggle v-if="!preferences.widget.languageToggle" class="mr-1" />
    </template>
    <template #user-dropdown>
      <UserDropdown
        :avatar
        :description="
          userStore.userInfo?.email || $t('pages.home.misc.emailNotSet')
        "
        :menus
        :tag-text="userStore.userInfo?.username"
        :text="userStore.userInfo?.realName"
        @clear-preferences-and-logout="handleLogout"
        @logout="handleLogout"
      />
    </template>
    <template #notification>
      <Badge :count="unreadCount" :offset="[-5, 6]" size="small">
        <Notification
          :dot="false"
          :notifications="notifications"
          @click="handleNotificationClick"
          @make-all="markAllNotificationsRead"
        />
      </Badge>
    </template>
    <template #lock-screen>
      <LockScreen :avatar @to-login="handleLogout" />
    </template>
  </ShellBasicLayout>
</template>
