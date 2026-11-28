import { describe, expect, it } from 'vitest';

import { resolveStorageUrl } from '../url';

describe('resolveStorageUrl', () => {
  it('空地址返回空字符串', () => {
    expect(resolveStorageUrl(undefined, '/dev-api')).toBe('');
    expect(resolveStorageUrl(null, '/dev-api')).toBe('');
    expect(resolveStorageUrl('   ', '/dev-api')).toBe('');
  });

  it('站点绝对路径补上 API 前缀', () => {
    expect(resolveStorageUrl('/upload/a.png', '/dev-api')).toBe(
      '/dev-api/upload/a.png',
    );
  });

  it('相对路径补上斜杠后再拼接', () => {
    expect(resolveStorageUrl('upload/a.png', '/prod-api')).toBe(
      '/prod-api/upload/a.png',
    );
  });

  it('API 基址带尾斜杠不会产生重复斜杠', () => {
    expect(resolveStorageUrl('/upload/a.png', '/dev-api/')).toBe(
      '/dev-api/upload/a.png',
    );
    expect(resolveStorageUrl('/upload/a.png', 'https://api.test/')).toBe(
      'https://api.test/upload/a.png',
    );
  });

  it('完整地址与协议相对地址原样返回', () => {
    expect(resolveStorageUrl('https://cdn.test/a.png', '/dev-api')).toBe(
      'https://cdn.test/a.png',
    );
    expect(resolveStorageUrl('http://cdn.test/a.png', '/dev-api')).toBe(
      'http://cdn.test/a.png',
    );
    expect(resolveStorageUrl('//cdn.test/a.png', '/dev-api')).toBe(
      '//cdn.test/a.png',
    );
  });

  it('内联资源原样返回', () => {
    expect(resolveStorageUrl('data:image/png;base64,AAA', '/dev-api')).toBe(
      'data:image/png;base64,AAA',
    );
    expect(resolveStorageUrl('blob:https://x/1', '/dev-api')).toBe(
      'blob:https://x/1',
    );
  });

  it('API 基址为空时保持原地址', () => {
    expect(resolveStorageUrl('/upload/a.png', '')).toBe('/upload/a.png');
    expect(resolveStorageUrl('/upload/a.png', undefined)).toBe('/upload/a.png');
  });
});
