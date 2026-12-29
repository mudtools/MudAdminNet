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

  onMounted(() => {
    document.addEventListener('visibilitychange', deps.onVisibilityChange);
    void deps.loadAll();
  });

  onActivated(() => {
    if (!activatedOnce) {
      activatedOnce = true;
      return;
    }
    void deps.loadAll();
  });

  onDeactivated(deps.disposePolling);

  onUnmounted(() => {
    document.removeEventListener(
      'visibilitychange',
      deps.onVisibilityChange,
    );
    deps.disposePolling();
  });
}
