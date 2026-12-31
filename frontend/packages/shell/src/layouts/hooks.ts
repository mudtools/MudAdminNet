import type { RouteLocationNormalizedLoaded } from 'vue-router';

import { computed } from 'vue';

import { usePreferences } from '@mud/core/preferences';

/**
 * Layout相关hook
 */
export function useLayoutHook() {
  const { preferences } = usePreferences();
  /**
   * 是否使用动画
   */
  const getEnabledTransition = computed(() => {
    const { transition } = preferences;
    return Boolean(transition.name && transition.enable);
  });

  /**
   * 获取路由过渡动画
   * @param _route
   */
  function getTransitionName(_route: RouteLocationNormalizedLoaded) {
    if (!getEnabledTransition.value) {
      return;
    }
    return preferences.transition.name;
  }

  return {
    getEnabledTransition,
    getTransitionName,
  };
}
