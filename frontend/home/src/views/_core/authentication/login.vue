<script setup lang="ts">
import type { AuthEntryConfig, CaptchaResponse } from '@/api';

import { computed, onMounted, reactive, ref } from 'vue';

import { authEntryConfig, captchaImage } from '@/api';
import { BIZ_APP_VERSION } from '@/config';
import { runtime } from '@/runtime';
import { useAuthStore } from '@/stores';
import { isClientVersionSupported } from '@mud/core';
import {
  Alert,
  Button,
  Form,
  FormItem,
  Input,
  InputPassword,
  Spin,
} from 'antdv-next';

const authStore = useAuthStore();
const entryConfig = ref<AuthEntryConfig>();
const entryError = ref('');
const entryLoading = ref(true);
const loginError = ref('');
const captchaLoading = ref(false);
const captcha = ref<CaptchaResponse>({
  captchaEnabled: false,
  img: '',
  uuid: '',
});
const formState = reactive({
  username: '',
  password: '',
  code: '',
});
const passwordLoginEnabled = computed(() =>
  entryConfig.value?.grantTypes.includes('password'),
);
const loginBlocked = computed(
  () => entryLoading.value || !!entryError.value || !passwordLoginEnabled.value,
);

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
  }
}

onMounted(loadEntryConfig);
</script>

<template>
  <Spin :spinning="entryLoading">
    <div class="w-full max-w-sm">
      <h2 class="mb-6 text-2xl font-semibold">登录业务工作台</h2>
      <Alert v-if="entryError" :message="entryError" show-icon type="error" />
      <Alert
        v-else-if="entryConfig && !passwordLoginEnabled"
        message="当前入口未开放密码登录"
        show-icon
        type="info"
      />
      <Alert
        v-if="loginError"
        class="mb-4"
        :message="loginError"
        show-icon
        type="error"
      />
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
          <Input v-model:value="formState.username" size="large" />
        </FormItem>
        <FormItem
          name="password"
          label="密码"
          :rules="[{ required: true, message: '请输入密码' }]"
        >
          <InputPassword v-model:value="formState.password" size="large" />
        </FormItem>
        <FormItem
          v-if="captcha.captchaEnabled"
          name="code"
          label="验证码"
          :rules="[{ required: true, message: '请输入验证码' }]"
        >
          <div class="flex gap-2">
            <Input v-model:value="formState.code" size="large" />
            <img
              class="h-10 w-28 cursor-pointer rounded-md border border-[var(--ant-color-border-secondary)] object-cover"
              :src="captcha.img"
              alt="点击刷新验证码"
              @click="loadCaptcha"
            />
          </div>
        </FormItem>
        <Button
          class="mt-2"
          block
          html-type="submit"
          :disabled="loginBlocked || captchaLoading"
          :loading="authStore.loginLoading"
          size="large"
          type="primary"
        >
          登录
        </Button>
      </Form>
    </div>
  </Spin>
</template>
