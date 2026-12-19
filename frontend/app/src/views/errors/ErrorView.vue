<script setup lang="ts">
import { computed } from 'vue';
import { useRoute, useRouter } from 'vue-router';

import { Button } from '@/adapters/mobile-ui';
import MudErrorState from '@/components/MudErrorState.vue';
import { $t as t } from '@/locales';
import { useNetwork, useSession } from '@/utils/inject';
import { resolveAppRedirect } from '@/utils/route';

const props = defineProps<{ code: '403' | '404' | 'error' }>();
const route = useRoute();
const router = useRouter();
const network = useNetwork();
const session = useSession();

const title = computed(() => {
  if (props.code === '403') return t('pages.app.errors.forbiddenTitle');
  if (props.code === '404') return t('pages.app.errors.notFoundTitle');
  return t('pages.app.errors.errorTitle');
});
const message = computed(() => {
  if (props.code === 'error') {
    return String(route.query.message || t('pages.app.errors.defaultMessage'));
  }
  return props.code === '403'
    ? t('pages.app.errors.forbiddenMessage')
    : t('pages.app.errors.notFoundMessage');
});
const retryText = computed(() =>
  props.code === 'error'
    ? t('pages.app.common.reload')
    : t('pages.app.errors.backHome'),
);

/**
 * 重试目标必须显式且不等于当前路由。
 *
 * 旧实现用 `router.back()`，而守卫在会话失效时又会把来源页 replace 成错误页，
 * 于是「重试」大概率回到同一个错误页，形成死循环。这里固定回首页或来源页。
 */
const retryTarget = computed(() =>
  props.code === 'error'
    ? resolveAppRedirect(route.query.redirect, '/', router)
    : '/',
);

function retry() {
  if (!network.online) {
    void router.replace({ name: 'offline' });
    return;
  }
  if (retryTarget.value === route.fullPath) {
    void router.replace({ name: 'home' });
    return;
  }
  void router.replace(retryTarget.value);
}
</script>

<template>
  <main class="center-page">
    <MudErrorState
      :message="message"
      :retry-text="retryText"
      :title="title"
      @retry="retry"
    />
    <div
      v-if="code === '403' && !session.authenticated"
      class="center-page__extra"
    >
      <Button
        plain
        round
        type="primary"
        @click="router.replace({ name: 'login' })"
      >
        {{ t('pages.app.errors.relogin') }}
      </Button>
    </div>
  </main>
</template>

<style scoped>
.center-page {
  display: flex;
  flex-direction: column;
  gap: var(--mud-space-3);
  align-items: center;
  justify-content: center;
  min-height: 100dvh;
  padding: var(--mud-space-6) var(--mud-mobile-page-gutter);
  background: var(--mud-color-background);
}

.center-page__extra {
  display: flex;
  justify-content: center;
}
</style>
