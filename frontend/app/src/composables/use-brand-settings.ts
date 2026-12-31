import { onMounted, onUnmounted } from 'vue';

import { useAppEventBus, useRuntime } from '@/utils/inject';
import { loadBrandSettings } from '@mud/core/branding';

/**
 * 登录后按系统参数覆盖品牌名（读取失败时保持构建期默认值）。
 *
 * 品牌参数随会话生效：登出后重新登录必须重拉，避免换账号/租户后仍显示上一账号的品牌。
 */
export function useBrandSettings() {
  const runtime = useRuntime();
  const events = useAppEventBus();
  let loaded = false;
  let inFlight: Promise<void> | undefined;
  // 会话代次：切换账号后旧会话的迟到响应不得把标记写成已加载，也不得复用旧请求
  let generation = 0;

  function load() {
    if (loaded || inFlight) return inFlight ?? Promise.resolve();
    const token = generation;
    const task = loadBrandSettings(async (key) => {
      const value = await runtime.http.get<string>(
        `/system/config/configKey/${key}`,
      );
      if (token === generation) {
        loaded = true;
      }
      return value;
    }).finally(() => {
      if (inFlight === task) {
        inFlight = undefined;
      }
    });
    inFlight = task;
    return task;
  }

  let removeSessionListener: (() => void) | undefined;

  onMounted(() => {
    void load();
    removeSessionListener = events.on('session:changed', (enabled) => {
      generation += 1;
      inFlight = undefined;
      loaded = false;
      if (enabled) {
        void load();
      }
    });
  });

  onUnmounted(() => {
    removeSessionListener?.();
    removeSessionListener = undefined;
  });
}
