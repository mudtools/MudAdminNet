import { computed, onScopeDispose, ref } from 'vue';
import { useRouter } from 'vue-router';

import { usePreferences } from '@mud/core/preferences';

function useContentSpinner() {
  const { preferences } = usePreferences();
  const spinning = ref(false);
  const startTime = ref(0);
  const router = useRouter();
  const minShowTime = 500; // 最小显示时间
  const enableLoading = computed(() => preferences.transition.loading);

  let hideTimer: ReturnType<typeof setTimeout> | undefined;
  let disposed = false;

  function clearHideTimer() {
    if (hideTimer !== undefined) {
      clearTimeout(hideTimer);
      hideTimer = undefined;
    }
  }

  // 结束加载动画
  const onEnd = () => {
    if (!enableLoading.value) {
      return;
    }
    const processTime = performance.now() - startTime.value;
    clearHideTimer();
    if (processTime < minShowTime) {
      hideTimer = setTimeout(() => {
        hideTimer = undefined;
        spinning.value = false;
      }, minShowTime - processTime);
    } else {
      spinning.value = false;
    }
  };

  // 路由前置守卫
  const removeBefore = router.beforeEach((to) => {
    if (to.meta.loaded || !enableLoading.value || to.meta.iframeSrc) {
      return true;
    }
    clearHideTimer();
    startTime.value = performance.now();
    spinning.value = true;
    return true;
  });

  // 路由后置守卫：vue-router 的 afterEach 不返回卸载函数，用 disposed 标记使其在卸载后失效
  router.afterEach((to) => {
    if (
      disposed ||
      to.meta.loaded ||
      !enableLoading.value ||
      to.meta.iframeSrc
    ) {
      return;
    }
    onEnd();
  });

  onScopeDispose(() => {
    disposed = true;
    clearHideTimer();
    removeBefore();
  });

  return { spinning };
}

export { useContentSpinner };
