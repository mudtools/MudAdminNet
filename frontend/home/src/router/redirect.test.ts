import { describe, expect, it } from 'vitest';

import { resolveSafeRedirect } from './redirect';

describe('resolveSafeRedirect', () => {
  const fallback = '/dashboard';

  it.each([
    '/messages',
    '/workflow/leave?businessId=leave%3A12#detail',
    '/search?keyword=a%2Fb',
    '/%2F%2Fexample.com',
  ])('保留内部路径 %s', (value) => {
    expect(resolveSafeRedirect(value, fallback)).toBe(value);
  });

  it('解码完整编码的内部路径', () => {
    expect(resolveSafeRedirect('%2Fmessages%3Fpage%3D2', fallback)).toBe(
      '/messages?page=2',
    );
  });

  it.each([
    undefined,
    null,
    '',
    ['/messages'],
    'messages',
    'https://example.com',
    '//example.com',
    '/\\example.com',
    '/messages\nnext',
    '%E0%A4%A',
  ])('拒绝非法目标 %j', (value) => {
    expect(resolveSafeRedirect(value, fallback)).toBe(fallback);
  });
});
