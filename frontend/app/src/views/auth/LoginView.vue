<script setup lang="ts">
import { computed, onMounted, reactive, ref } from 'vue';
import { useRoute, useRouter } from 'vue-router';

import {
  Button,
  Checkbox,
  Field,
  Form,
  Icon,
  showToast,
} from '@/adapters/mobile-ui';
import { APP_CLIENT_ID } from '@/config';
import { errorMessage } from '@/utils/errors';
import { useMobileApi, useNetwork, useSession } from '@/utils/inject';
import { safeRedirect } from '@/utils/route';
import { LOGIN_NOTICE_MESSAGES } from '@mud/core';
import { BRAND_LOGO_URL, MOBILE_APP_NAME } from '@mud/core/branding';

const session = useSession();
const network = useNetwork();
const api = useMobileApi();
const route = useRoute();
const router = useRouter();
const form = reactive({
  code: '',
  password: '',
  username: '',
  uuid: '',
});
const showPassword = ref(false);
const captchaEnabled = ref(false);
const captchaImage = ref('');
const captchaLoading = ref(false);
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

async function loadCaptcha() {
  if (!network.online) return;
  captchaLoading.value = true;
  captchaError.value = '';
  try {
    const result = await api.captcha();
    captchaEnabled.value = result.captchaEnabled;
    form.uuid = result.captchaEnabled ? result.uuid : '';
    form.code = '';
    captchaImage.value = result.captchaEnabled
      ? result.img.startsWith('data:')
        ? result.img
        : `data:image/png;base64,${result.img}`
      : '';
  } catch (reason) {
    captchaEnabled.value = true;
    captchaImage.value = '';
    form.uuid = '';
    captchaError.value = errorMessage(reason);
  } finally {
    captchaLoading.value = false;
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
  if (captchaEnabled.value && (!form.code.trim() || !form.uuid)) {
    error.value = '请输入验证码。';
    return;
  }
  try {
    await session.login(
      {
        code: captchaEnabled.value ? form.code.trim() : undefined,
        password: form.password,
        username: form.username.trim(),
        uuid: captchaEnabled.value ? form.uuid : undefined,
      },
      redirect.value,
    );
  } catch (reason) {
    error.value = errorMessage(reason);
    if (captchaEnabled.value) void loadCaptcha();
  }
}

function relogin() {
  form.password = '';
  error.value = '';
  void router.replace({ name: 'login', query: { redirect: redirect.value } });
}
</script>

<template>
  <div class="login-page">
    <section class="brand">
      <img
        class="logo"
        :src="BRAND_LOGO_URL"
        :alt="MOBILE_APP_NAME"
        width="62"
        height="62"
      />
      <h1>{{ MOBILE_APP_NAME }}</h1>
      <p>移动审批工作台</p>
    </section>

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
        :right-icon="showPassword ? 'eye-o' : 'closed-eye-o'"
        autocomplete="current-password"
        label="密码"
        left-icon="lock"
        placeholder="请输入密码"
        :type="showPassword ? 'text' : 'password'"
        @click-right-icon="showPassword = !showPassword"
      />
      <template v-if="captchaEnabled">
        <Field
          v-model="form.code"
          :disabled="session.loginLoading"
          autocomplete="one-time-code"
          label="验证码"
          maxlength="6"
          placeholder="请输入验证码"
          right-icon="refresh"
          @click-right-icon="loadCaptcha"
        />
        <div class="captcha-row">
          <button
            v-if="captchaImage"
            class="captcha-refresh"
            type="button"
            aria-label="刷新登录验证码"
            :disabled="captchaLoading"
            @click="loadCaptcha"
          >
            <img :src="captchaImage" alt="登录验证码" />
          </button>
          <span v-else>{{
            captchaLoading ? '验证码加载中…' : '验证码加载失败'
          }}</span>
          <button type="button" :disabled="captchaLoading" @click="loadCaptcha">
            换一张
          </button>
        </div>
        <p v-if="captchaError" class="form-error" role="alert">
          {{ captchaError }}
        </p>
      </template>
      <p v-if="error" class="form-error" role="alert">{{ error }}</p>
      <p v-else-if="noticeMessage" class="form-error" role="alert">
        {{ noticeMessage }}
      </p>
      <Button
        block
        :loading="session.loginLoading"
        native-type="submit"
        type="primary"
      >
        登录
      </Button>
    </Form>

    <div class="identity">
      <Checkbox :model-value="true" disabled>移动端独立会话</Checkbox>
      <span>客户端 {{ APP_CLIENT_ID }}</span>
    </div>
    <p v-if="session.loginExpired" class="expired-tip">
      上次会话已过期，请重新登录。
      <button type="button" @click="relogin">重新登录</button>
    </p>
    <button
      v-if="!network.online"
      class="offline-action"
      type="button"
      @click="showToast('网络已断开')"
    >
      <Icon name="warning-o" /> 当前离线
    </button>
  </div>
</template>

<style scoped>
.login-page {
  box-sizing: border-box;
  min-height: 100vh;
  padding: calc(64px + env(safe-area-inset-top)) 22px 32px;
  background: linear-gradient(180deg, #eaf3ff 0, #f7f8fa 42%);
}

.brand {
  text-align: center;
}

.logo {
  display: block;
  width: 62px;
  height: 62px;
  margin: 0 auto 16px;
  object-fit: contain;
}

h1 {
  margin: 0 0 6px;
  font-size: 26px;
  color: #17233d;
}

.brand p {
  margin: 0;
  font-size: 14px;
  color: var(--van-text-color-2);
}

.login-form {
  padding: 8px 16px 20px;
  margin-top: 34px;
  background: #fff;
  border-radius: 14px;
  box-shadow: 0 8px 30px rgb(22 119 255 / 8%);
}

.login-form :deep(.van-cell) {
  min-height: 56px;
}

.form-error {
  margin: 8px 0;
  font-size: 13px;
  line-height: 1.5;
  color: var(--van-danger-color);
}

.captcha-row {
  display: flex;
  gap: 10px;
  align-items: center;
  min-height: 44px;
  padding: 0 16px 12px;
  font-size: 12px;
  color: var(--van-text-color-2);
}

.captcha-refresh {
  display: flex;
  align-items: center;
  width: 96px;
  min-height: var(--mud-mobile-touch-target);
  padding: 0;
  background: none;
  border: 0;
}

.captcha-refresh img {
  width: 96px;
  height: 36px;
  object-fit: contain;
  background: #f7f8fa;
}

.captcha-row button {
  min-height: var(--mud-mobile-touch-target);
  margin-left: auto;
  color: var(--van-primary-color);
  background: none;
  border: 0;
}

.identity {
  display: flex;
  flex-direction: column;
  gap: 5px;
  align-items: center;
  margin-top: 18px;
  font-size: 12px;
  color: var(--van-text-color-2);
}

.expired-tip {
  margin-top: 24px;
  font-size: 12px;
  color: var(--van-text-color-2);
  text-align: center;
}

.expired-tip button,
.offline-action {
  min-height: var(--mud-mobile-touch-target);
  color: var(--van-primary-color);
  background: none;
  border: 0;
}

.expired-tip button {
  display: inline-flex;
  align-items: center;
}

.offline-action {
  display: flex;
  gap: 4px;
  align-items: center;
  margin: 18px auto 0;
  font-size: 12px;
  background: none;
}
</style>
