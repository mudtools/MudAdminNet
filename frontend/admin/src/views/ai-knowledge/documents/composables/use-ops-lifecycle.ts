import { onActivated, onDeactivated, onMounted, onUnmounted } from 'vue';

/**
 * 文档运维页生命周期：首挂拉取全部数据，KeepAlive 重新激活时补拉并恢复轮询，
 * 失活与卸载时停止轮询并解绑可见性监听。
 */
export function useOpsLifecycle(deps: {
  disposePolling: () => void;
  loadAll: () => Promise<unknown>;
  onVisibilityChange: () => void;
}) {
  let activatedOnce = false;
  let active = false;

  /** 失活期间页面仍挂在文档上，可见性变化不能触发后台刷新 */
  function handleVisibility() {
    if (!active) {
      return;
    }
    deps.onVisibilityChange();
  }

  onMounted(() => {
    active = true;
    document.addEventListener('visibilitychange', handleVisibility);
    void deps.loadAll();
  });

  onActivated(() => {
    active = true;
    if (!activatedOnce) {
      activatedOnce = true;
      return;
    }
    void deps.loadAll();
  });

  onDeactivated(() => {
    active = false;
    deps.disposePolling();
  });

  onUnmounted(() => {
    active = false;
    document.removeEventListener('visibilitychange', handleVisibility);
    deps.disposePolling();
  });
}
