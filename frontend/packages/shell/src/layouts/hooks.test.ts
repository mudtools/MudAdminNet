import type { RouteLocationNormalizedLoadedGeneric } from 'vue-router';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import { useLayoutHook } from './hooks';

const state = vi.hoisted(() => ({
  preferences: {
    transition: { enable: true, name: 'fade' },
  },
}));

vi.mock('@mud/core/preferences', async () => {
  const { reactive: createReactive } = await import('vue');
  return {
    usePreferences: () => ({
      preferences: createReactive(state.preferences),
    }),
  };
});

beforeEach(() => {
  state.preferences.transition.enable = true;
  state.preferences.transition.name = 'fade';
});

function routeWith(name: string) {
  return { name } as RouteLocationNormalizedLoadedGeneric;
}

describe('useLayoutHook', () => {
  it('过渡配置启用且命名时返回过渡名，关闭或未命名时返回 undefined', () => {
    const enabled = useLayoutHook();

    expect(enabled.getEnabledTransition.value).toBe(true);
    expect(enabled.getTransitionName(routeWith('A'))).toBe('fade');

    state.preferences.transition.enable = false;
    const disabled = useLayoutHook();
    expect(disabled.getEnabledTransition.value).toBe(false);
    expect(disabled.getTransitionName(routeWith('A'))).toBeUndefined();

    state.preferences.transition.enable = true;
    state.preferences.transition.name = '';
    const unnamed = useLayoutHook();
    expect(unnamed.getEnabledTransition.value).toBe(false);
    expect(unnamed.getTransitionName(routeWith('A'))).toBeUndefined();
  });
});
