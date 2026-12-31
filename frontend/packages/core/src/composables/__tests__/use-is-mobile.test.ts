import { isRef } from 'vue';

import { describe, expect, it } from 'vitest';

import { useIsMobile } from '../use-is-mobile';

describe('useIsMobile', () => {
  it('返回布尔值的响应式引用', () => {
    const { isMobile } = useIsMobile();
    expect(isRef(isMobile)).toBe(true);
    expect(typeof isMobile.value).toBe('boolean');
  });
});
