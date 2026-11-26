<script setup lang="ts">
import { computed, reactive, ref } from 'vue';
import { useRoute, useRouter } from 'vue-router';

import {
  Button,
  Checkbox,
  Field,
  Form,
  Icon,
  Toast,
} from '@/adapters/mobile-ui';
import { APP_CLIENT_ID } from '@/config';
import { errorMessage } from '@/utils/errors';
import { useNetwork, useSession } from '@/utils/inject';
import { safeRedirect } from '@/utils/route';

const session = useSession();
const network = useNetwork();
const route = useRoute();
const router = useRouter();
const form = reactive({ password: '', username: '' });
const showPassword = ref(false);
const error = ref('');
const redirect = computed(() => safeRedirect(route.query.redirect));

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
  try {
    await session.login(
      { password: form.password, username: form.username.trim() },
      redirect.value,
    );
  } catch (reason) {
    error.value = errorMessage(reason);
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
      <div class="logo">M</div>
      <h1>MudAdmin</h1>
      <p>移动审批工作台</p>
    </section>

    <Form class="login-form" @submit.prevent="submit">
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
      <p v-if="error" class="form-error" role="alert">{{ error }}</p>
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
      @click="Toast('网络已断开')"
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
  display: flex;
  align-items: center;
  justify-content: center;
  width: 62px;
  height: 62px;
  margin: 0 auto 16px;
  font-size: 30px;
  font-weight: 700;
  color: #fff;
  background: var(--van-primary-color);
  border-radius: 18px;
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
  color: var(--van-primary-color);
  border: 0;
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
