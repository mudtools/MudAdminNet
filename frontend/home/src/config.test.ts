import { resolveShareBaseUrl } from '@/config';
import { buildShareUrl } from '@mud/documents/share';
import { describe, expect, it } from 'vitest';

describe('业务端文档分享基址', () => {
  it('相对管理端入口按当前站点解析为绝对地址', () => {
    expect(resolveShareBaseUrl('https://mud.example.com')).toBe(
      'https://mud.example.com/admin/',
    );
  });

  it('组合分享地址时落在管理端匿名落地页', () => {
    const base = resolveShareBaseUrl('https://mud.example.com');

    expect(buildShareUrl(base, 'abc_def')).toBe(
      'https://mud.example.com/admin/s/abc_def',
    );
  });
});
