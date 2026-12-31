import { describe, expect, it } from 'vitest';

import { buildShareUrl, normalizeShareBaseUrl } from '../index';

describe('分享链接基址', () => {
  it('空基址回退根路径并补末尾斜杠', () => {
    expect(normalizeShareBaseUrl('')).toBe('/');
    expect(normalizeShareBaseUrl('   ')).toBe('/');
    expect(normalizeShareBaseUrl('/admin')).toBe('/admin/');
    expect(normalizeShareBaseUrl('/admin/')).toBe('/admin/');
    expect(normalizeShareBaseUrl('/admin ')).toBe('/admin/');
  });

  it('拼接分享码并做 URL 编码', () => {
    expect(buildShareUrl('/admin/', 'abc123')).toBe('/admin/s/abc123');
    expect(buildShareUrl('', 'a/b')).toBe('/s/a%2Fb');
    expect(buildShareUrl('/m', 'x+y')).toBe('/m/s/x%2By');
    expect(buildShareUrl('/admin/', '')).toBe('/admin/s/');
  });
});
