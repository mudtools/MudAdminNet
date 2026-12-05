<script setup lang="ts">
import { computed, onMounted, reactive, ref } from 'vue';
import { useRoute, useRouter } from 'vue-router';

import { Button, Field, Form, Icon } from '@/adapters/mobile-ui';
import MudCard from '@/components/MudCard.vue';
import { errorMessage } from '@/utils/errors';
import { useMobileApi, useNetwork, useSession } from '@/utils/inject';
import { safeRedirect } from '@/utils/route';
import { LOGIN_NOTICE_MESSAGES } from '@mud/core';
import { BRAND_LOGO_URL, MOBILE_APP_NAME } from '@mud/core/branding';

/**
 * 验证码状态。
 *
 * `failed` 只表示「验证码接口没拿到结果」，**不代表服务端要求验证码**：
 * 过去失败时直接把 `captchaEnabled` 置 true 且 uuid 清空，用户既没有验证码可填、
 * 刷新也未必成功，登录被永久锁死。现在失败态只禁用提交并给出明确的刷新入口。
 */
type CaptchaState = 'failed' | 'idle' | 'loading' | 'ready';

const session = useSession();
const network = useNetwork();
const api = useMobileApi();
const route = useRoute();
const router = useRouter();
const form = reactive({ code: '', password: '', username: '' });
const showPassword = ref(false);
const captchaState = ref<CaptchaState>('idle');
const captchaRequired = ref(false);
const captchaUuid = ref('');
const captchaImage = ref('');
const captchaError = ref('');
const error = ref('');
const redirect = computed(() => safeRedirect(route.query.redirect));
/** 平台级错误码回跳登录页时携带的提示（会话失效 / 客户端停用 / 版本过低） */
const noticeMessage = computed(() => {
  const notice = route.query.notice;
  if (typeof notice !== 'string' || !(notice in LOGIN_NOTICE_MESSAGES)) {
    return '';
  }
  return LOGIN_NOTICE_MESSAGES[notice as keyof typeof LOGIN_NOTICE_MESSAGES];
});
/** 版本过低时提供升级入口；未配置商店/下载地址时退化为文字引导。 */
const upgradeUrl = computed(() => {
  const value = (import.meta.env as unknown as Record<string, unknown>)
    .VITE_APP_UPGRADE_URL;
  return typeof value === 'string' && /^https?:\/\//i.test(value) ? value : '';
});
const isUpgradeNotice = computed(() => route.query.notice === 'upgrade');

async function loadCaptcha() {
  if (captchaState.value === 'loading') return;
  if (!network.online) {
    captchaState.value = 'failed';
    captchaError.value = '网络已断开，无法加载验证码。';
    return;
  }
  captchaState.value = 'loading';
  captchaError.value = '';
  try {
    const result = await api.captcha();
    captchaRequired.value = result.captchaEnabled;
    captchaUuid.value = result.captchaEnabled ? result.uuid : '';
    form.code = '';
    captchaImage.value = result.captchaEnabled
      ? result.img.startsWith('data:')
        ? result.img
        : `data:image/png;base64,${result.img}`
      : '';
    captchaState.value = 'ready';
  } catch (reason) {
    captchaState.value = 'failed';
    captchaError.value = `${errorMessage(reason)}请点击“刷新验证码”重试。`;
  }
}

onMounted(() => void loadCaptcha());

async function submit() {
  if (session.loginLoading) return;
  error.value = '';
  if (!form.username.trim()) {
    error.value = '请输入用户名。';
    return;
  }
  if (!form.password) {
    error.value = '请输入密码。';
    return;
  }
  if (!network.online) {
    error.value = '网络已断开，请恢复连接后登录。';
    return;
  }
  if (captchaState.value !== 'ready') {
    error.value = '验证码尚未就绪，请先点击“刷新验证码”。';
    return;
  }
  if (captchaRequired.value && (!form.code.trim() || !captchaUuid.value)) {
    error.value = '请输入验证码。';
    return;
  }
  try {
    await session.login(
      {
        code: captchaRequired.value ? form.code.trim() : undefined,
        password: form.password,
        username: form.username.trim(),
        uuid: captchaRequired.value ? captchaUuid.value : undefined,
      },
      redirect.value,
    );
  } catch (reason) {
    error.value = errorMessage(reason);
    // 验证码一次性失效：失败后必须换一张，用户才能继续重试（绝不能因此锁死）。
    if (captchaRequired.value) void loadCaptcha();
  }
}

function reload() {
  form.password = '';
  error.value = '';
  void router.replace({ name: 'login', query: { redirect: redirect.value } });
}
</script>

<template>
  <div class="login-page">
    <header class="login-brand">
      <img
        class="login-brand__logo"
        :src="BRAND_LOGO_URL"
        :alt="MOBILE_APP_NAME"
        width="56"
        height="56"
      />
      <h1 class="login-brand__title">{{ MOBILE_APP_NAME }}</h1>
      <p class="login-brand__subtitle">移动审批工作台</p>
    </header>

    <MudCard class="login-card" elevated :padded="false">
      <Form class="login-form" @submit="submit">
        <Field
          v-model="form.username"
          :disabled="session.loginLoading"
          autocomplete="username"
          clearable
          label="用户名"
          left-icon="user-o"
          placeholder="请输入用户名"
        />
        <Field
          v-model="form.password"
          :disabled="session.loginLoading"
          autocomplete="current-password"
          label="密码"
          left-icon="lock"
          placeholder="请输入密码"
          :type="showPassword ? 'text' : 'password'"
        >
          <template #right-icon>
            <button
              class="login-form__toggle"
              type="button"
              :aria-label="showPassword ? '隐藏密码' : '显示密码'"
              :aria-pressed="showPassword"
              @click="showPassword = !showPassword"
            >
              <Icon :name="showPassword ? 'eye-o' : 'closed-eye'" size="18" />
            </button>
          </template>
        </Field>

        <div
          v-if="captchaRequired || captchaState === 'failed'"
          class="captcha"
        >
          <Field
            v-if="captchaRequired"
            v-model="form.code"
            :disabled="session.loginLoading"
            autocomplete="one-time-code"
            label="验证码"
            maxlength="6"
            placeholder="请输入验证码"
          />
          <div class="captcha__row">
            <button
              v-if="captchaImage"
              class="captcha__image"
              type="button"
              aria-label="刷新登录验证码"
              :disabled="captchaState === 'loading'"
              @click="loadCaptcha"
            >
              <img :src="captchaImage" alt="登录验证码" />
            </button>
            <span v-else class="captcha__placeholder">
              {{
                captchaState === 'loading' ? '验证码加载中…' : '验证码未就绪'
              }}
            </span>
            <button
              class="captcha__refresh"
              type="button"
              :disabled="captchaState === 'loading'"
              @click="loadCaptcha"
            >
              {{ captchaState === 'failed' ? '刷新验证码' : '换一张' }}
            </button>
          </div>
          <p v-if="captchaError" class="form-error" role="alert">
            {{ captchaError }}
          </p>
        </div>

        <p v-if="error" class="form-error" role="alert">{{ error }}</p>
        <p v-else-if="noticeMessage" class="form-notice" role="status">
          {{ noticeMessage }}
        </p>

        <div v-if="isUpgradeNotice" class="upgrade">
          <p class="upgrade__text">当前版本已停止服务，请升级后重新登录。</p>
          <a
            v-if="upgradeUrl"
            class="upgrade__action"
            :href="upgradeUrl"
            rel="noopener noreferrer"
            target="_blank"
          >
            获取新版本
          </a>
          <p v-else class="upgrade__hint">
            请前往应用商店或联系管理员获取最新版本。
          </p>
        </div>

        <Button
          block
          class="login-submit"
          :disabled="captchaState === 'failed' || captchaState === 'loading'"
          :loading="session.loginLoading"
          native-type="submit"
          type="primary"
        >
          登录
        </Button>
      </Form>
    </MudCard>
    <div class="login-extra">
      <button
        v-if="!network.online"
        class="login-extra__offline"
        type="button"
        @click="loadCaptcha"
      >
        <Icon name="warning-o" size="16" />
        当前离线，点击重试
      </button>
      <button class="login-extra__reset" type="button" @click="reload">
        清空并重新输入
      </button>
    </div>
  </div>
</template>

<style scoped>
.login-page {
  box-sizing: border-box;
  display: flex;
  flex-direction: column;
  gap: var(--mud-space-6);
  min-height: 100dvh;
  padding: calc(var(--mud-space-8) + env(safe-area-inset-top))
    var(--mud-mobile-page-gutter)
    calc(var(--mud-space-6) + env(safe-area-inset-bottom));
  background: var(--mud-color-background);
}

.login-brand {
  display: flex;
  flex-direction: column;
  gap: var(--mud-space-2);
  align-items: center;
  text-align: center;
}

.login-brand__logo {
  width: 56px;
  height: 56px;
  object-fit: contain;
}

.login-brand__title {
  margin: 0;
  font-size: var(--mud-font-size-2xl);
  font-weight: var(--mud-font-weight-semibold);
  line-height: var(--mud-line-height-tight);
  color: var(--mud-color-text);
}

.login-brand__subtitle {
  margin: 0;
  font-size: var(--mud-font-size-sm);
  color: var(--mud-color-text-tertiary);
}

.login-card {
  padding: var(--mud-space-2) 0;
}

.login-form :deep(.van-cell) {
  min-height: 56px;
}

.login-form__toggle {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  min-width: var(--mud-mobile-touch-target);
  min-height: var(--mud-mobile-touch-target);
  color: var(--mud-color-text-tertiary);
  background: none;
  border: 0;
}

.captcha {
  padding-bottom: var(--mud-space-2);
}

.captcha__row {
  display: flex;
  gap: var(--mud-space-3);
  align-items: center;
  min-height: var(--mud-mobile-touch-target);
  padding: 0 var(--mud-space-4);
}

.captcha__image {
  display: flex;
  align-items: center;
  min-height: var(--mud-mobile-touch-target);
  padding: 0;
  background: none;
  border: 0;
}

.captcha__image img {
  width: 108px;
  height: 40px;
  object-fit: contain;
  background: var(--mud-color-surface-sunken);
  border: 1px solid var(--mud-color-border);
  border-radius: var(--mud-radius-sm);
}

.captcha__placeholder {
  font-size: var(--mud-font-size-sm);
  color: var(--mud-color-text-tertiary);
}

.captcha__refresh {
  min-height: var(--mud-mobile-touch-target);
  padding: 0 var(--mud-space-2);
  margin-left: auto;
  font-size: var(--mud-font-size-sm);
  color: var(--mud-color-primary);
  background: none;
  border: 0;
}

.form-error,
.form-notice {
  margin: var(--mud-space-2) var(--mud-space-4);
  font-size: var(--mud-font-size-sm);
  line-height: var(--mud-line-height-base);
}

.form-error {
  color: var(--mud-color-danger-text);
}

.form-notice {
  color: var(--mud-color-warning-text);
}

.upgrade {
  display: flex;
  flex-direction: column;
  gap: var(--mud-space-2);
  align-items: flex-start;
  padding: var(--mud-space-3) var(--mud-space-4);
  margin: var(--mud-space-2) var(--mud-space-4);
  background: var(--mud-color-warning-soft);
  border-radius: var(--mud-radius-md);
}

.upgrade__text,
.upgrade__hint {
  margin: 0;
  font-size: var(--mud-font-size-sm);
  line-height: var(--mud-line-height-base);
  color: var(--mud-color-warning-text);
}

.upgrade__action {
  display: inline-flex;
  align-items: center;
  min-height: var(--mud-mobile-touch-target);
  padding: 0 var(--mud-space-4);
  font-size: var(--mud-font-size-sm);
  color: var(--mud-color-on-primary);
  text-decoration: none;
  background: var(--mud-color-primary);
  border-radius: var(--mud-radius-full);
}

.login-submit {
  width: calc(100% - var(--mud-space-4) * 2);
  margin: var(--mud-space-4) var(--mud-space-4) var(--mud-space-4);
}

.login-extra {
  display: flex;
  flex-direction: column;
  gap: var(--mud-space-2);
  align-items: center;
}

.login-extra__offline,
.login-extra__reset {
  display: inline-flex;
  gap: var(--mud-space-1);
  align-items: center;
  min-height: var(--mud-mobile-touch-target);
  padding: 0 var(--mud-space-3);
  font-size: var(--mud-font-size-sm);
  color: var(--mud-color-primary);
  background: none;
  border: 0;
}

.login-extra__offline {
  color: var(--mud-color-warning-text);
}
</style>
