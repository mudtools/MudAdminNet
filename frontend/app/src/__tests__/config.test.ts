import type { ImportMetaEnv } from '@/env';

import { resolveAppConfig } from '@/config';
import { describe, expect, it } from 'vitest';

function env(overrides: Partial<ImportMetaEnv> = {}): ImportMetaEnv {
  return {
    BASE_URL: '/m/',
    DEV: true,
    MODE: 'development',
    PROD: false,
    SSR: false,
    VITE_API_BASE_URL: '/dev-api',
    VITE_API_ENCRYPT: 'false',
    VITE_APP_NAMESPACE: 'mud-app',
    ...overrides,
  };
}

describe('移动端运行配置', () => {
  it('关闭接口加密时允许不携带 RSA 公钥', () => {
    expect(resolveAppConfig(env(), 'development').enableEncryption).toBe(false);
  });

  it('缺少 VITE_APP_NAMESPACE 时拒绝启动', () => {
    expect(() =>
      resolveAppConfig(env({ VITE_APP_NAMESPACE: undefined }), 'development'),
    ).toThrow('VITE_APP_NAMESPACE');
  });

  it('命名空间由 env 基名拼出版本与环境后缀', () => {
    const { namespace } = resolveAppConfig(env(), 'development');
    expect(namespace.startsWith('mud-app-')).toBe(true);
    expect(namespace.endsWith('-dev')).toBe(true);
  });

  it('开启接口加密但缺少 RSA 公钥时拒绝启动', () => {
    expect(() =>
      resolveAppConfig(env({ VITE_API_ENCRYPT: 'true' }), 'development'),
    ).toThrow('启用接口加密时必须配置');
  });

  it('配置公钥时保留加密开关与公钥', () => {
    const config = resolveAppConfig(
      env({
        VITE_API_ENCRYPT: 'true',
        VITE_RSA_PUBLIC_KEY: 'public',
      }),
      'development',
    );
    expect(config.enableEncryption).toBe(true);
    expect(config.publicKey).toBe('public');
  });
});
