<script setup lang="ts">
import { onMounted, onUnmounted, ref } from 'vue';
import { useRoute, useRouter } from 'vue-router';

import { $t } from '@/locales';
import { useAuthStore } from '@/stores';
import { BusinessException } from '@mud/contracts/http';
import { Button, Result, Spin } from 'antdv-next';

const route = useRoute();
const router = useRouter();
const authStore = useAuthStore();
const exchanging = ref(false);
const error = ref('');
let disposed = false;

onMounted(async () => {
  const rawTicket = route.query.ticket;
  const deviceId = route.query.deviceId;
  const redirect = route.query.redirect;
  // 前后端生成的票据不带空白字符，trim 用于拦住全空白的伪造参数
  const ticket = typeof rawTicket === 'string' ? rawTicket.trim() : '';
  if (!ticket) {
    error.value = $t('pages.home.extra.entry.missingTicket');
    return;
  }

  // 导航可能被守卫取消/重定向，失败不应中断换票
  try {
    await router.replace({
      path: '/auth/entry',
      query: typeof redirect === 'string' ? { redirect } : {},
    });
  } catch (cause) {
    console.error(cause);
  }
  if (disposed) {
    return;
  }
  exchanging.value = true;
  try {
    await authStore.exchangeLogin(
      ticket,
      typeof deviceId === 'string' ? deviceId : undefined,
    );
  } catch (cause) {
    console.error(cause);
    error.value =
      cause instanceof BusinessException
        ? cause.message
        : $t('pages.home.extra.entry.invalidTicket');
  } finally {
    if (!disposed) {
      exchanging.value = false;
    }
  }
});

onUnmounted(() => {
  disposed = true;
});
</script>

<template>
  <div class="flex min-h-64 items-center justify-center">
    <Spin
      v-if="exchanging"
      size="large"
      :tip="$t('pages.home.extra.entry.entering')"
    />
    <Result
      v-else-if="error"
      status="error"
      :title="$t('pages.home.extra.entry.failedTitle')"
      :sub-title="error"
    >
      <template #extra>
        <Button type="primary" @click="router.push('/auth/login')">
          {{ $t('pages.home.extra.entry.backToLogin') }}
        </Button>
      </template>
    </Result>
  </div>
</template>
