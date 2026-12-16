/**
 * 队列轮询：存在处理中 / 同步中 / 待处理时每 5s 刷新，避免长期空轮询。
 * 标签页不可见时不发请求，重新可见时立即补一次。
 */
export function useQueuePolling(
  refresh: () => unknown,
  isActive: () => boolean,
) {
  let polling: null | ReturnType<typeof setInterval> = null;

  function poll() {
    if (document.visibilityState === 'hidden') {
      return;
    }
    void refresh();
  }

  /** 每次列表加载完成后调用：按当前行状态决定是否续期 */
  function refreshPollingState() {
    if (isActive() && polling === null) {
      polling = setInterval(poll, 5_000);
    } else if (!isActive() && polling !== null) {
      clearInterval(polling);
      polling = null;
    }
  }

  function handleVisibilityChange() {
    if (document.visibilityState === 'visible') {
      poll();
    }
  }

  function dispose() {
    if (polling !== null) {
      clearInterval(polling);
      polling = null;
    }
  }

  return { dispose, handleVisibilityChange, poll, refreshPollingState };
}
