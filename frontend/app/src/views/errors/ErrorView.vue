<script setup lang="ts">
import { computed } from 'vue';
import { useRoute, useRouter } from 'vue-router';

import { Button, Empty, Toast } from '@/adapters/mobile-ui';
import { useNetwork } from '@/utils/inject';
import { safeRedirect } from '@/utils/route';

const props = defineProps<{ code: '403' | '404' | 'error' }>();
const route = useRoute();
const router = useRouter();
const network = useNetwork();
const title = computed(
  () =>
    ({ '403': '无访问权限', '404': '页面不存在', error: '页面加载失败' })[
      props.code
    ],
);
const message = computed(() =>
  props.code === 'error'
    ? String(route.query.message || '请求处理失败，请稍后重试。')
    : props.code === '403'
      ? '当前账号没有访问该页面或办理该任务的权限。'
      : '页面地址可能已变更或已被移除。',
);

function retry() {
  if (!network.online) {
    Toast('网络已断开，请恢复连接后重试');
    return;
  }
  if (props.code === 'error' && window.history.length > 1) router.back();
  else void router.replace({ name: 'home' });
}
</script>

<template>
  <main class="center-page">
    <Empty :description="title">
      <p>{{ message }}</p>
      <Button type="primary" @click="retry">{{
        code === 'error' ? '重试' : '返回首页'
      }}</Button>
    </Empty>
  </main>
</template>

<style scoped>
.center-page {
  align-items: center;
  display: flex;
  justify-content: center;
  min-height: 100vh;
  padding: 24px;
}
.center-page :deep(p) {
  color: var(--van-text-color-2);
  font-size: 13px;
  line-height: 1.7;
  margin: 0 0 20px;
  text-align: center;
}
</style>
