<script lang="ts" setup>
import type { CSSProperties } from 'vue';

import { computed, onMounted, ref, watch } from 'vue';
import { useRouter } from 'vue-router';

import { issueBizEntryTicket } from '@/api';
import {
  preferences,
  updatePreferences,
  usePreferences,
} from '@/core/preferences';
import { useWatermark } from '@/hooks';
import { $t, i18n } from '@/locales';
import { runtime } from '@/runtime';
import { useAuthStore, useUserStore } from '@/stores';
import { openWindow, resolveAssetUrl } from '@/utils';
import { useVersionUpdate } from '@/utils/check-update';
import { UserOutlined } from '@antdv-next/icons';
import { getBrandTexts, loadBrandSettings } from '@mud/core/branding';
import { GITEE_LINK } from '@mud/foundation';
import { GiteeIcon, LayoutGrid } from '@mud/ui/icons';
import { Badge, message, Watermark } from 'antdv-next';

import { useNotification } from './hooks/notification';
import { ShellBasicLayout } from './shell';
import { LockScreen, Notification, UserDropdown } from './widgets';

const userStore = useUserStore();
const authStore = useAuthStore();
const router = useRouter();
const { destroyWatermark, updateWatermark, watermark } = useWatermark();
const { isDark } = usePreferences();
const switchingToBiz = ref(false);

const watermarkStyle: CSSProperties = {
  height: '100vh',
  inset: 0,
  pointerEvents: 'none',
  position: 'fixed',
  width: '100vw',
  zIndex: 999,
};

const menus = computed(() => {
  const defaultMenus = [
    {
      handler: () => {
        void handleEnterBiz();
      },
      icon: LayoutGrid,
      text: '进入业务工作台',
    },
    {
      handler: () => {
        router.push('/profile');
      },
      icon: UserOutlined,
      text: $t('ui.widgets.profile'),
    },
    {
      handler: () => {
        openWindow(GITEE_LINK, {
          target: '_blank',
        });
      },
      icon: GiteeIcon,
      iconClass: 'text-red-800',
      text: 'Gitee项目地址',
    },
  ];
  return defaultMenus;
});

const avatar = computed(() => {
  return (
    resolveAssetUrl(userStore.userInfo?.avatarUrl) ||
    preferences.app.defaultAvatar
  );
});

async function handleEnterBiz() {
  if (switchingToBiz.value) {
    return;
  }
  switchingToBiz.value = true;
  try {
    const ticket = await issueBizEntryTicket();
    const baseUrl =
      import.meta.env.VITE_BIZ_ENTRY_URL ??
      (import.meta.env.DEV ? 'http://127.0.0.1:5667/' : '/biz/');
    const entryUrl = new URL(baseUrl, window.location.origin);
    entryUrl.pathname = `${entryUrl.pathname.replace(/\/+$/, '')}/auth/entry`;
    entryUrl.searchParams.set('ticket', ticket.ticket);
    entryUrl.searchParams.set('deviceId', ticket.deviceId);
    openWindow(entryUrl.toString(), { target: '_blank' });
  } catch (error) {
    console.error(error);
    message.error('无法进入业务工作台，请稍后重试。');
  } finally {
    switchingToBiz.value = false;
  }
}

async function handleLogout() {
  /**
   * 主动登出不需要带跳转地址
   */
  await authStore.logout(false);
}

const {
  notifyStore,
  notificationTabList,
  currentTab,
  handleNotificationClick,
  isPreviewOpen,
  NoticePreviewModal,
} = useNotification();

watch(
  () => ({
    enable: preferences.app.watermark,
    content: preferences.app.watermarkContent,
    isDark: isDark.value,
  }),
  async ({ enable, content }) => {
    if (enable) {
      await updateWatermark({
        content:
          content ||
          `${userStore.userInfo?.username} - ${userStore.userInfo?.realName}`,
      });
    } else {
      destroyWatermark();
    }
  },
  {
    immediate: true,
  },
);
// 检测版本更新
useVersionUpdate();

// 登录后按系统参数覆盖品牌名与端类型（读取失败时保持构建期默认值）
function syncBrandPreferences() {
  const { name, subtitle } = getBrandTexts('admin', (key) =>
    String($t(key)),
  );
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
    <template #user-dropdown>
      <UserDropdown
        :avatar
        :menus
        :text="userStore.userInfo?.realName"
        :description="userStore.userInfo?.email || '未设置邮箱'"
        :tag-text="userStore.userInfo?.username"
        @logout="handleLogout"
        @clear-preferences-and-logout="handleLogout"
      />
    </template>
    <template #notification>
      <Badge
        :count="notifyStore.unreadNotifications.length"
        :offset="[-5, 6]"
        size="small"
      >
        <Notification
          :dot="false"
          :keep-open="isPreviewOpen"
          :notifications="notifyStore.notificationList"
          :tab-list="notificationTabList"
          v-model:current-tab="currentTab"
          @click="handleNotificationClick"
          @make-all="notifyStore.setAllRead"
        />
      </Badge>

      <NoticePreviewModal />
    </template>
    <template #lock-screen>
      <LockScreen :avatar @to-login="handleLogout" />
    </template>
  </ShellBasicLayout>
  <Watermark
    v-if="watermark.visible"
    v-bind="watermark.props"
    :style="watermarkStyle"
  />
</template>
