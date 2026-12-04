<script setup lang="ts">
import type { AuthEntryConfig, CaptchaResponse } from '@/api';

import { computed, onMounted, reactive, ref } from 'vue';
import { useRoute } from 'vue-router';

import { authEntryConfig, captchaImage } from '@/api';
import { BIZ_APP_VERSION, BIZ_CLIENT_ID } from '@/config';
import { runtime } from '@/runtime';
import { useAuthStore } from '@/stores';
import { LoadingOutlined, LockOutlined, UserOutlined } from '@antdv-next/icons';
import { isClientVersionSupported, LOGIN_NOTICE_MESSAGES } from '@mud/core';
import { buildRememberUsernameStorageKey } from '@mud/foundation';
import { AuthFormShell } from '@mud/shell/auth';
import {
  Button,
  Checkbox,
  Form,
  FormItem,
  Input,
  InputPassword,
} from 'antdv-next';

const REMEMBER_USERNAME_KEY = buildRememberUsernameStorageKey(BIZ_CLIENT_ID);
let rememberedUsername = '';
try {
  rememberedUsername = localStorage.getItem(REMEMBER_USERNAME_KEY) || '';
} catch (error) {
  console.warn('无法读取本机保存的账号。', error);
}

const authStore = useAuthStore();
const route = useRoute();
const entryConfig = ref<AuthEntryConfig>();
const entryError = ref('');
const entryLoading = ref(true);
const loginError = ref('');
const captchaLoading = ref(false);
const rememberMe = ref(!!rememberedUsername);
const captcha = ref<CaptchaResponse>({
  captchaEnabled: false,
  img: '',
  uuid: '',
});
const formState = reactive({
  username: rememberedUsername,
  password: '',
  code: '',
});
const passwordLoginEnabled = computed(() =>
  entryConfig.value?.grantTypes.includes('password'),
);
const loginBlocked = computed(
  () => entryLoading.value || !!entryError.value || !passwordLoginEnabled.value,
);

/** 平台级错误码回跳登录页时携带的提示（会话失效 / 客户端停用 / 版本过低） */
const noticeMessage = computed(() => {
  const notice = route.query.notice;
  if (typeof notice !== 'string' || !(notice in LOGIN_NOTICE_MESSAGES)) {
    return '';
  }
  return LOGIN_NOTICE_MESSAGES[notice as keyof typeof LOGIN_NOTICE_MESSAGES];
});

async function loadCaptcha() {
  captchaLoading.value = true;
  try {
    const response = await captchaImage();
    captcha.value = {
      ...response,
      img: response.captchaEnabled
        ? `data:image/png;base64,${response.img}`
        : '',
    };
    return true;
  } catch (error) {
    console.error(error);
    return false;
  } finally {
    captchaLoading.value = false;
  }
}

async function loadEntryConfig() {
  entryLoading.value = true;
  entryError.value = '';
  try {
    const config = await authEntryConfig({
      clientId: runtime.clientId,
      deviceType: 'pc',
    });
    entryConfig.value = config;
    if (!config.enabled) {
      entryError.value = '当前客户端不存在或已停用，请联系管理员';
      return;
    }
    if (!isClientVersionSupported(BIZ_APP_VERSION, config.minClientVersion)) {
      entryError.value = `当前客户端版本过低，请升级至 ${config.minClientVersion} 后重试`;
      return;
    }
    if (passwordLoginEnabled.value && config.captchaEnabled) {
      if (!(await loadCaptcha())) {
        entryError.value = '验证码加载失败，请刷新页面后重试';
      }
    }
  } catch (error) {
    console.error(error);
    entryError.value = '无法读取入口配置，请确认服务端已升级后重试';
  } finally {
    entryLoading.value = false;
  }
}

async function handleSubmit() {
  if (loginBlocked.value) {
    return;
  }
  loginError.value = '';
  try {
    await authStore.authLogin({
      code: captcha.value.captchaEnabled ? formState.code : undefined,
      grantType: 'password',
      password: formState.password,
      username: formState.username,
      uuid: captcha.value.captchaEnabled ? captcha.value.uuid : undefined,
    });
  } catch (error) {
    console.error(error);
    loginError.value = '登录失败，请检查账号、密码或验证码后重试。';
    formState.code = '';
    if (captcha.value.captchaEnabled) {
      await loadCaptcha();
    }
    return;
  }

  try {
    if (rememberMe.value) {
      localStorage.setItem(REMEMBER_USERNAME_KEY, formState.username);
    } else {
      localStorage.removeItem(REMEMBER_USERNAME_KEY);
    }
  } catch (error) {
    console.warn('无法更新本机保存的账号。', error);
  }
}

onMounted(loadEntryConfig);
</script>

<template>
  <div class="w-full">
    <div class="mb-8">
      <h2
        class="text-foreground mb-2.5 text-[26px] leading-9 font-semibold tracking-tight lg:text-[28px]"
      >
        欢迎回来
      </h2>
      <p class="text-muted-foreground text-sm leading-relaxed">
        使用企业账号登录业务工作台
      </p>
    </div>

    <AuthFormShell
      :error="loginError || entryError"
      :info="
        noticeMessage ||
        (entryConfig && !passwordLoginEnabled
          ? '当前入口未开放密码登录，请联系管理员'
          : '')
      "
      :loading="entryLoading"
    >
      <Form
        v-if="passwordLoginEnabled"
        :model="formState"
        layout="vertical"
        @finish="handleSubmit"
      >
        <FormItem
          name="username"
          label="账号"
          :rules="[{ required: true, message: '请输入账号' }]"
        >
          <Input
            v-model:value="formState.username"
            allow-clear
            autocomplete="username"
            class="auth-field"
            placeholder="请输入账号"
            size="large"
          >
            <template #prefix>
              <UserOutlined class="text-muted-foreground" />
            </template>
          </Input>
        </FormItem>

        <FormItem
          name="password"
          label="密码"
          :rules="[{ required: true, message: '请输入密码' }]"
        >
          <InputPassword
            v-model:value="formState.password"
            autocomplete="current-password"
            class="auth-field"
            placeholder="请输入密码"
            size="large"
          >
            <template #prefix>
              <LockOutlined class="text-muted-foreground" />
            </template>
          </InputPassword>
        </FormItem>

        <FormItem
          v-if="captcha.captchaEnabled"
          name="code"
          label="验证码"
          :rules="[{ required: true, message: '请输入验证码' }]"
        >
          <div class="flex w-full items-stretch">
            <Input
              v-model:value="formState.code"
              autocomplete="off"
              class="auth-field captcha-field min-w-0 flex-1"
              placeholder="请输入验证码"
              size="large"
            />
            <button
              class="captcha-trigger relative h-10 w-[108px] shrink-0"
              type="button"
              :aria-busy="captchaLoading"
              :aria-label="captchaLoading ? '正在加载验证码' : '刷新验证码'"
              :disabled="captchaLoading"
              @click="loadCaptcha"
            >
              <img
                class="size-full object-contain"
                :src="captcha.img"
                alt="验证码"
              />
              <LoadingOutlined
                v-if="captchaLoading"
                class="captcha-mask absolute inset-0"
                spin
                aria-hidden="true"
              />
            </button>
          </div>
        </FormItem>

        <div class="mt-1 mb-6 flex items-center justify-between gap-3">
          <Checkbox v-model:checked="rememberMe" name="rememberMe">
            记住账号
          </Checkbox>
          <span class="text-muted-foreground text-xs">仅在本机保存账号</span>
        </div>

        <Button
          :class="{ 'cursor-wait': authStore.loginLoading }"
          class="auth-submit h-11 w-full rounded-xl text-sm font-medium"
          html-type="submit"
          :disabled="loginBlocked || captchaLoading"
          :loading="authStore.loginLoading"
          aria-label="登录业务工作台"
          size="large"
          type="primary"
        >
          登录
        </Button>
      </Form>
    </AuthFormShell>
  </div>
</template>

<style scoped>
.auth-field.ant-input,
.auth-field.ant-input-affix-wrapper {
  border-radius: 12px;
  transition:
    border-color 0.2s ease,
    box-shadow 0.2s ease;
}

.auth-field.ant-input-affix-wrapper-focused {
  box-shadow: 0 0 0 3px var(--ant-color-primary-bg);
}

.captcha-field.ant-input {
  border-radius: 12px 0 0 12px;
}

.captcha-trigger,
.captcha-mask {
  display: flex;
  align-items: center;
  justify-content: center;
}

.captcha-trigger {
  overflow: hidden;
  background: var(--ant-color-bg-container);
  border: 1px solid var(--ant-color-border-secondary);
  border-radius: 0 12px 12px 0;
  transition: border-color 0.2s ease;
}

.captcha-trigger:hover:not(:disabled) {
  border-color: var(--ant-color-primary);
}

.captcha-trigger:focus-visible {
  outline: 2px solid var(--ant-color-primary);
  outline-offset: 2px;
}

.captcha-trigger:disabled {
  cursor: not-allowed;
}

.captcha-mask {
  color: var(--ant-color-primary);
  background: color-mix(
    in srgb,
    var(--ant-color-bg-container) 68%,
    transparent
  );
}

.auth-submit {
  box-shadow: 0 8px 20px -10px
    color-mix(in srgb, var(--ant-color-primary) 65%, transparent);
  transition:
    transform 0.22s ease,
    box-shadow 0.22s ease;
}

.auth-submit:hover {
  box-shadow: 0 12px 26px -10px
    color-mix(in srgb, var(--ant-color-primary) 75%, transparent);
  transform: translateY(-1px);
}

.auth-submit:active {
  transform: translateY(0);
}

@media (prefers-reduced-motion: reduce) {
  .auth-submit {
    transition: none;
  }

  .auth-submit:hover {
    transform: none;
  }
}
</style>
