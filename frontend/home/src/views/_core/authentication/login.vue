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
import { useI18n } from '@mud/ui/locales';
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
  // i18n-ignore：日志按项目约定使用中文
  console.warn('无法读取本机保存的账号。', error);
}

const { t } = useI18n() as unknown as {
  t: (key: string, args?: Record<string, unknown>) => string;
};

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
  return t(`pages.home.auth.notice.${notice}`);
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
      entryError.value = t('pages.home.auth.clientDisabled');
      return;
    }
    if (!isClientVersionSupported(BIZ_APP_VERSION, config.minClientVersion)) {
      entryError.value = t('pages.home.auth.versionTooLow', {
        version: config.minClientVersion,
      });
      return;
    }
    if (passwordLoginEnabled.value && config.captchaEnabled) {
      if (!(await loadCaptcha())) {
        entryError.value = t('pages.home.auth.captchaLoadFailed');
      }
    }
  } catch (error) {
    console.error(error);
    entryError.value = t('pages.home.auth.entryConfigFailed');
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
    loginError.value = t('pages.home.auth.loginFailed');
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
    // i18n-ignore：日志按项目约定使用中文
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
        {{ $t('pages.home.auth.welcome') }}
      </h2>
      <p class="text-muted-foreground text-sm leading-relaxed">
        {{ $t('pages.home.auth.subtitle') }}
      </p>
    </div>

    <AuthFormShell
      :error="loginError || entryError"
      :info="
        noticeMessage ||
        (entryConfig && !passwordLoginEnabled
          ? $t('pages.home.auth.passwordLoginDisabled')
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
          :label="$t('pages.home.auth.username')"
          :rules="[
            {
              required: true,
              message: $t('pages.home.auth.usernamePlaceholder'),
            },
          ]"
        >
          <Input
            v-model:value="formState.username"
            allow-clear
            autocomplete="username"
            class="auth-field"
            :placeholder="$t('pages.home.auth.usernamePlaceholder')"
            size="large"
          >
            <template #prefix>
              <UserOutlined class="text-muted-foreground" />
            </template>
          </Input>
        </FormItem>

        <FormItem
          name="password"
          :label="$t('pages.home.auth.password')"
          :rules="[
            {
              required: true,
              message: $t('pages.home.auth.passwordPlaceholder'),
            },
          ]"
        >
          <InputPassword
            v-model:value="formState.password"
            autocomplete="current-password"
            class="auth-field"
            :placeholder="$t('pages.home.auth.passwordPlaceholder')"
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
          :label="$t('pages.home.auth.captcha')"
          :rules="[
            {
              required: true,
              message: $t('pages.home.auth.captchaPlaceholder'),
            },
          ]"
        >
          <div class="flex w-full items-stretch">
            <Input
              v-model:value="formState.code"
              autocomplete="off"
              class="auth-field captcha-field min-w-0 flex-1"
              :placeholder="$t('pages.home.auth.captchaPlaceholder')"
              size="large"
            />
            <button
              class="captcha-trigger relative h-10 w-[108px] shrink-0"
              type="button"
              :aria-busy="captchaLoading"
              :aria-label="
                captchaLoading
                  ? $t('pages.home.auth.captchaLoading')
                  : $t('pages.home.auth.captchaRefresh')
              "
              :disabled="captchaLoading"
              @click="loadCaptcha"
            >
              <img
                class="size-full object-contain"
                :src="captcha.img"
                :alt="$t('pages.home.auth.captcha')"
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
            {{ $t('pages.home.auth.rememberMe') }}
          </Checkbox>
          <span class="text-muted-foreground text-xs">
            {{ $t('pages.home.auth.rememberTip') }}
          </span>
        </div>

        <Button
          :class="{ 'cursor-wait': authStore.loginLoading }"
          class="auth-submit h-11 w-full rounded-xl text-sm font-medium"
          html-type="submit"
          :disabled="loginBlocked || captchaLoading"
          :loading="authStore.loginLoading"
          :aria-label="$t('pages.home.auth.submitAria')"
          size="large"
          type="primary"
        >
          {{ $t('pages.home.auth.submit') }}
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
