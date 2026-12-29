import type { AiKnowledgeCompileHealthVo } from '@/api/ai/knowledge/model';

import {
  computed,
  onActivated,
  onDeactivated,
  onMounted,
  onUnmounted,
  ref,
  watch,
} from 'vue';

import { aiKnowledgeCompileHealth } from '@/api/ai/knowledge';

/**
 * 编译健康加载与轮询：存在编译中文档时按间隔静默刷新，
 * 标签页隐藏或面板失活时暂停，回到页面立即补一次快照。
 */
export function useCompileHealth(
  getKnowledgeId: () => string,
  getRefreshToken: () => number,
  loadFailedMessage: string,
  pollInterval = 5000,
) {
  const health = ref<AiKnowledgeCompileHealthVo | null>(null);
  const loading = ref(false);
  const error = ref('');
  const lastRefreshedAt = ref<null | number>(null);

  const compilingCount = computed(
    () =>
      (health.value?.details ?? []).filter(
        (item) => item.status === 'compiling',
      ).length,
  );

  const lastRefreshedText = computed(() =>
    lastRefreshedAt.value
      ? new Date(lastRefreshedAt.value).toLocaleTimeString()
      : '-',
  );

  async function load(silent = false) {
    if (!silent) {
      loading.value = true;
    }
    error.value = '';
    try {
      health.value = await aiKnowledgeCompileHealth(getKnowledgeId());
      lastRefreshedAt.value = Date.now();
    } catch (caught) {
      // 瞬时失败保留上一次快照：轮询抖动不应把已加载的面板打成错误态
      error.value =
        caught instanceof Error ? caught.message : loadFailedMessage;
    } finally {
      loading.value = false;
    }
  }

  let timer: number | undefined;

  function stopPolling() {
    if (timer !== undefined) {
      window.clearInterval(timer);
      timer = undefined;
    }
  }

  async function poll() {
    if (document.visibilityState === 'hidden') {
      return;
    }
    await load(true);
  }

  function restartPolling() {
    stopPolling();
    if (compilingCount.value === 0) {
      return;
    }
    timer = window.setInterval(() => void poll(), pollInterval);
  }

  function handleVisibilityChange() {
    if (document.visibilityState !== 'visible') {
      return;
    }
    void poll();
    restartPolling();
  }

  watch(compilingCount, restartPolling);

  onMounted(() => {
    window.addEventListener('visibilitychange', handleVisibilityChange);
  });

  /** 首挂时 onMounted 的立即加载已取过快照，首激活只登记标记，避免双请求 */
  let activatedOnce = false;

  onActivated(() => {
    if (!activatedOnce) {
      activatedOnce = true;
      return;
    }
    void poll();
    restartPolling();
  });

  onDeactivated(stopPolling);

  onUnmounted(() => {
    stopPolling();
    window.removeEventListener('visibilitychange', handleVisibilityChange);
  });

  watch(
    () => [getKnowledgeId(), getRefreshToken()],
    () => void load(true),
    { immediate: true },
  );

  return {
    compilingCount,
    error,
    health,
    lastRefreshedAt,
    lastRefreshedText,
    load,
    loading,
  };
}
