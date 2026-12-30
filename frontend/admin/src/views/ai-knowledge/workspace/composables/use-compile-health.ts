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
  let active = true;
  let loadToken = 0;

  /**
   * 活跃任务数：排队（pending）与编译中（compiling）合计。
   * 新队列入队后先 pending，必须把它算进轮询条件，否则领取前会停止刷新。
   */
  const activeTaskCount = computed(
    () =>
      (health.value?.details ?? []).filter(
        (item) => item.status === 'pending' || item.status === 'compiling',
      ).length,
  );

  /** 兼容旧消费方：纯 compiling 计数（后端汇总亦提供，这里以明细为准） */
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
    const token = ++loadToken;
    if (!silent) {
      loading.value = true;
    }
    error.value = '';
    try {
      const result = await aiKnowledgeCompileHealth(getKnowledgeId());
      if (token !== loadToken) {
        return;
      }
      health.value = result;
      lastRefreshedAt.value = Date.now();
    } catch (caught) {
      if (token !== loadToken) {
        return;
      }
      // 瞬时失败保留上一次快照：轮询抖动不应把已加载的面板打成错误态
      error.value =
        caught instanceof Error ? caught.message : loadFailedMessage;
    } finally {
      if (token === loadToken) {
        loading.value = false;
      }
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
    if (!active || document.visibilityState === 'hidden') {
      return;
    }
    await load(true);
  }

  function restartPolling() {
    stopPolling();
    if (!active || activeTaskCount.value === 0) {
      return;
    }
    timer = window.setInterval(() => void poll(), pollInterval);
  }

  function handleVisibilityChange() {
    if (!active || document.visibilityState !== 'visible') {
      return;
    }
    void poll();
    restartPolling();
  }

  watch(activeTaskCount, restartPolling);

  onMounted(() => {
    active = true;
    window.addEventListener('visibilitychange', handleVisibilityChange);
  });

  /** 首挂时 onMounted 的立即加载已取过快照，首激活只登记标记，避免双请求 */
  let activatedOnce = false;

  onActivated(() => {
    active = true;
    if (!activatedOnce) {
      activatedOnce = true;
      return;
    }
    void poll();
    restartPolling();
  });

  onDeactivated(() => {
    active = false;
    stopPolling();
  });

  onUnmounted(() => {
    active = false;
    stopPolling();
    window.removeEventListener('visibilitychange', handleVisibilityChange);
  });

  // 切换知识库时先清空旧库快照，避免新快照到达前短暂展示上一个库的健康数据
  watch(getKnowledgeId, () => {
    health.value = null;
    error.value = '';
    lastRefreshedAt.value = null;
  });

  watch(
    () => [getKnowledgeId(), getRefreshToken()],
    () => void load(true),
    { immediate: true },
  );

  return {
    activeTaskCount,
    compilingCount,
    error,
    health,
    lastRefreshedAt,
    lastRefreshedText,
    load,
    loading,
  };
}
