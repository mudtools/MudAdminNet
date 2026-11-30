/**
 * 移除并销毁首屏 loading 遮罩。
 *
 * 遮罩由 Vite 的 `injectAppLoading` 插件注入到 `index.html`，位于 `#app` 之外；
 * 应用挂载完成后必须主动移除，否则遮罩以 `position: fixed` 全屏覆盖在应用之上。
 *
 * 通过先添加隐藏类触发淡出动画，动画结束后再移除节点，避免渲染过快产生闪烁。
 */
export function unmountGlobalLoading() {
  const loadingElement =
    document.querySelector<HTMLElement>('#__app-loading__');

  if (!loadingElement) {
    return;
  }

  loadingElement.classList.add('hidden');
  loadingElement.style.opacity = '0';
  loadingElement.style.pointerEvents = 'none';

  // 查找所有需要移除的注入 loading 元素
  const injectLoadingElements = document.querySelectorAll(
    '[data-app-loading^="inject"]',
  );

  const removeLoading = () => {
    loadingElement.removeEventListener('transitionend', handleTransitionEnd);
    window.clearTimeout(fallbackTimer);
    loadingElement.remove();
    injectLoadingElements.forEach((el) => el.remove());
  };

  // 忽略内容层冒泡上来的过渡事件，等待 loading 本体淡出完成
  const handleTransitionEnd = (event: Event) => {
    if (
      event.target !== loadingElement ||
      (event as TransitionEvent).propertyName !== 'opacity'
    ) {
      return;
    }

    removeLoading();
  };

  loadingElement.addEventListener('transitionend', handleTransitionEnd);
  // 样式表尚未注入或浏览器跳过过渡时，transitionend 可能不会触发。
  const fallbackTimer = window.setTimeout(removeLoading, 1000);
}
