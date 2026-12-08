<script setup lang="ts">
import type { ThemeModeType } from '@mud/core/preferences';
import type { SupportedLanguagesType } from '@mud/foundation/i18n';

import { computed, ref } from 'vue';

import { Button, Dialog, Icon, Tag } from '@/adapters/mobile-ui';
import MudCard from '@/components/MudCard.vue';
import MudListItem from '@/components/MudListItem.vue';
import MudPage from '@/components/MudPage.vue';
import MudSectionTitle from '@/components/MudSectionTitle.vue';
import MudSegmented from '@/components/MudSegmented.vue';
import MudSheet from '@/components/MudSheet.vue';
import { useAppLocale } from '@/composables/use-locale';
import { useAppTheme } from '@/composables/use-theme';
import { APP_CLIENT_ID, APP_VERSION } from '@/config';
import { errorMessage } from '@/utils/errors';
import { useAppEventBus, useNetwork, useSession } from '@/utils/inject';
import { resolveStorageUrl } from '@mud/foundation';

const session = useSession();
const network = useNetwork();
const events = useAppEventBus();
const { currentPreset, isDark, presets, setThemeColor, setThemeMode, state } =
  useAppTheme();
const { locale: appLocale, options: localeOptions, setLocale } = useAppLocale();
const loggingOut = ref(false);
const aboutOpen = ref(false);

const modeOptions = [
  { label: '跟随系统', value: 'auto' },
  { label: '浅色', value: 'light' },
  { label: '深色', value: 'dark' },
];

/** 后端本地存储只返回 `/upload/...` 站点路径，原生包与 H5 都需补上 API 基址 */
const avatarSrc = computed(() =>
  resolveStorageUrl(
    session.userInfo?.avatarUrl || session.userInfo?.avatar,
    import.meta.env.VITE_API_BASE_URL || '',
  ),
);

const mode = computed({
  get: () => state.mode,
  set: (value: number | string) => setThemeMode(value as ThemeModeType),
});

const locale = computed({
  get: () => appLocale.value,
  set: (value: number | string) => setLocale(value as SupportedLanguagesType),
});

function selectPreset(color: string) {
  setThemeColor(color);
}

async function logout() {
  if (loggingOut.value) return;
  loggingOut.value = true;
  try {
    await Dialog.confirm({
      message: '确定退出当前移动端账号吗？',
      title: '退出登录',
    });
    await session.logout();
  } catch (reason) {
    if (reason !== 'cancel' && reason !== 'close') {
      Dialog.alert({ message: errorMessage(reason) });
    }
  } finally {
    loggingOut.value = false;
  }
}
</script>

<template>
  <MudPage class="profile-page" title="我的">
    <header class="profile-hero">
      <div class="profile-hero__avatar">
        <Icon v-if="!avatarSrc" name="user-o" size="34" />
        <img v-else :src="avatarSrc" alt="用户头像" />
      </div>
      <div class="profile-hero__identity">
        <h2 class="profile-hero__name">
          {{ session.userInfo?.realName || session.userInfo?.username }}
        </h2>
        <p class="profile-hero__dept">
          {{ session.userInfo?.deptName || '未设置部门' }}
        </p>
        <div class="profile-hero__tags">
          <Tag plain type="primary">{{
            network.source === 'native' ? 'APP' : 'H5'
          }}</Tag>
          <Tag v-for="role in session.userInfo?.roles || []" :key="role" plain>
            {{ role }}
          </Tag>
        </div>
      </div>
    </header>

    <MudSectionTitle title="账号与安全" />
    <div class="profile-group">
      <MudListItem
        icon="phone-o"
        title="手机号"
        :meta="session.userInfo?.phoneNumber || '未绑定'"
      />
      <MudListItem
        icon="envelope-o"
        title="邮箱"
        :meta="session.userInfo?.email || '未绑定'"
      />
      <MudListItem icon="desktop-o" title="登录设备" to="/devices" />
      <MudListItem
        icon="info-o"
        title="关于"
        :meta="APP_VERSION"
        @click="aboutOpen = true"
      />
    </div>

    <MudSectionTitle
      title="外观"
      subtitle="切换后立即生效，并随账号偏好保存在本机"
    />
    <MudCard class="profile-appearance">
      <MudSegmented v-model="mode" :options="modeOptions" />
      <p class="profile-appearance__label">
        主题色 · {{ currentPreset?.name ?? '自定义' }}
      </p>
      <div class="swatches" role="radiogroup" aria-label="主题色">
        <button
          v-for="preset in presets"
          :key="preset.id"
          class="swatches__item"
          :class="{ 'is-active': currentPreset?.id === preset.id }"
          type="button"
          role="radio"
          :aria-checked="currentPreset?.id === preset.id"
          :aria-label="`主题色：${preset.name}`"
          :style="{ backgroundColor: preset.color }"
          @click="selectPreset(preset.color)"
        >
          <Icon
            v-if="currentPreset?.id === preset.id"
            class="swatches__check"
            name="success"
            size="16"
          />
        </button>
      </div>
      <p class="profile-appearance__hint">
        当前为{{
          isDark ? '深色' : '浅色'
        }}界面；跟随系统会随手机系统主题自动切换。
      </p>
      <p class="profile-appearance__label">{{ $t('preferences.language') }}</p>
      <MudSegmented v-model="locale" :options="localeOptions" />
    </MudCard>

    <MudSheet v-model="aboutOpen" title="关于">
      <dl class="diagnostics__list">
        <div>
          <dt>应用版本</dt>
          <dd>{{ APP_VERSION }}</dd>
        </div>
        <div>
          <dt>客户端标识</dt>
          <dd>{{ APP_CLIENT_ID }}</dd>
        </div>
        <div>
          <dt>消息通道</dt>
          <dd>{{ network.source === 'native' ? '原生推送' : '消息中心' }}</dd>
        </div>
        <div>
          <dt>会话策略</dt>
          <dd>独立存储 / 服务端统一失效</dd>
        </div>
      </dl>
      <Button
        v-if="network.source === 'native'"
        block
        plain
        size="small"
        @click="events.emit('push:retry', undefined)"
      >
        重新注册原生推送
      </Button>
      <p class="diagnostics__hint">
        推送注册失败或系统通知权限变更后可用，站内信始终可用。
      </p>
    </MudSheet>

    <div class="profile-logout">
      <Button block :loading="loggingOut" plain type="danger" @click="logout">
        退出登录
      </Button>
    </div>
  </MudPage>
</template>

<style scoped>
.profile-page {
  background: var(--mud-color-background);
}

.profile-hero {
  display: flex;
  gap: var(--mud-space-4);
  align-items: center;
  padding: var(--mud-space-5) var(--mud-mobile-page-gutter) var(--mud-space-6);
  color: var(--mud-color-on-primary);
  background: linear-gradient(
    135deg,
    var(--mud-color-primary),
    var(--mud-color-primary-gradient-end)
  );
}

.profile-hero__avatar {
  display: flex;
  flex: 0 0 62px;
  align-items: center;
  justify-content: center;
  height: 62px;
  overflow: hidden;
  background: var(--mud-color-primary-soft);
  border-radius: var(--mud-radius-full);
}

.profile-hero__avatar :deep(.van-icon) {
  color: var(--mud-color-primary);
}

.profile-hero__avatar img {
  width: 100%;
  height: 100%;
  object-fit: cover;
}

.profile-hero__identity {
  display: flex;
  flex-direction: column;
  gap: var(--mud-space-1);
  min-width: 0;
}

.profile-hero__name {
  margin: 0;
  font-size: var(--mud-font-size-xl);
  font-weight: var(--mud-font-weight-semibold);
  line-height: var(--mud-line-height-tight);
}

.profile-hero__dept {
  margin: 0;
  font-size: var(--mud-font-size-sm);
  opacity: 0.88;
}

.profile-hero__tags {
  display: flex;
  flex-wrap: wrap;
  gap: var(--mud-space-1);
  margin-top: var(--mud-space-1);
}

.profile-hero__tags :deep(.van-tag) {
  color: var(--mud-color-on-primary);
  background: var(--mud-color-primary-soft);
  border-color: var(--mud-color-primary-soft);
}

.profile-group {
  display: flex;
  flex-direction: column;
  gap: var(--mud-space-2);
  padding: 0 var(--mud-mobile-page-gutter);
}

.profile-appearance {
  margin: 0 var(--mud-mobile-page-gutter);
}

.profile-appearance__label {
  margin: var(--mud-space-4) 0 var(--mud-space-2);
  font-size: var(--mud-font-size-sm);
  font-weight: var(--mud-font-weight-medium);
  color: var(--mud-color-text-secondary);
}

.profile-appearance__hint {
  margin: var(--mud-space-3) 0 0;
  font-size: var(--mud-font-size-xs);
  line-height: var(--mud-line-height-base);
  color: var(--mud-color-text-tertiary);
}

.swatches {
  display: grid;
  grid-template-columns: repeat(4, minmax(0, 1fr));
  gap: var(--mud-space-3);
}

.swatches__item {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  min-height: var(--mud-mobile-touch-target);
  border: 2px solid transparent;
  border-radius: var(--mud-radius-md);
  transition: transform var(--mud-duration-fast) var(--mud-ease-standard);
}

.swatches__item:active {
  transform: scale(0.98);
}

.swatches__item.is-active {
  border-color: var(--mud-color-text);
}

.swatches__check {
  color: var(--mud-color-on-primary);
}

.diagnostics__list {
  display: flex;
  flex-direction: column;
  gap: var(--mud-space-2);
  margin: 0 0 var(--mud-space-3);
  font-size: var(--mud-font-size-sm);
}

.diagnostics__list > div {
  display: flex;
  gap: var(--mud-space-3);
  justify-content: space-between;
}

.diagnostics__list dt {
  color: var(--mud-color-text-tertiary);
}

.diagnostics__list dd {
  margin: 0;
  color: var(--mud-color-text);
  text-align: right;
}

.diagnostics__hint {
  margin: var(--mud-space-2) 0 var(--mud-space-4);
  font-size: var(--mud-font-size-xs);
  color: var(--mud-color-text-tertiary);
}

.profile-logout {
  padding: var(--mud-space-6) var(--mud-mobile-page-gutter)
    calc(var(--mud-space-6) + env(safe-area-inset-bottom));
}
</style>
