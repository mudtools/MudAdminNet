import { resolveShareBaseUrl } from '@/config';
import { buildShareUrl } from '@mud/documents/share';
import { describe, expect, it, vi } from 'vitest';

describe('业务端文档分享基址', () => {
  it('相对管理端入口按当前站点解析为绝对地址', () => {
    expect(resolveShareBaseUrl('https://mud.example.com')).toBe(
      'https://mud.example.com/admin/',
    );
  });

  it('绝对管理端入口原样返回', async () => {
    vi.resetModules();
    vi.stubEnv('VITE_BIZ_ADMIN_ENTRY_URL', 'https://admin.example.com/entry/');
    try {
      const { resolveShareBaseUrl: resolve } = await import('@/config');
      expect(resolve('https://mud.example.com')).toBe(
        'https://admin.example.com/entry/',
      );
    } finally {
      vi.unstubAllEnvs();
      vi.resetModules();
    }
  });

  it('组合分享地址时落在管理端匿名落地页', () => {
    const base = resolveShareBaseUrl('https://mud.example.com');

    expect(buildShareUrl(base, 'abc_def')).toBe(
      'https://mud.example.com/admin/s/abc_def',
    );
  });
});
