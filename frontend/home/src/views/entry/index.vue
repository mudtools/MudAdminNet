<script setup lang="ts">
import { onMounted, ref } from 'vue';
import { useRoute, useRouter } from 'vue-router';

import { useAuthStore } from '@/stores';
import { BusinessException } from '@mud/contracts/http';
import { Button, Result, Spin } from 'antdv-next';

const route = useRoute();
const router = useRouter();
const authStore = useAuthStore();
const exchanging = ref(false);
const error = ref('');

onMounted(async () => {
  const ticket = route.query.ticket;
  const deviceId = route.query.deviceId;
  const redirect = route.query.redirect;
  if (typeof ticket !== 'string' || !ticket) {
    error.value = '入口票据缺失，请从管理端重新进入。';
    return;
  }

  await router.replace({
    path: '/auth/entry',
    query: typeof redirect === 'string' ? { redirect } : {},
  });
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
        : '入口票据无效、已过期或当前账号无权进入业务工作台。';
  } finally {
    exchanging.value = false;
  }
});
</script>

<template>
  <div class="flex min-h-64 items-center justify-center">
    <Spin v-if="exchanging" size="large" tip="正在进入业务工作台" />
    <Result
      v-else-if="error"
      status="error"
      title="无法进入业务工作台"
      :sub-title="error"
    >
      <template #extra>
        <Button type="primary" @click="router.push('/auth/login')">
          返回登录
        </Button>
      </template>
    </Result>
  </div>
</template>
