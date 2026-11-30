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
    ...overrides,
  };
}

describe('移动端运行配置', () => {
  it('关闭接口加密时允许不携带 RSA 密钥', () => {
    expect(resolveAppConfig(env(), 'development').enableEncryption).toBe(false);
  });

  it('开启接口加密但缺少任一 RSA 密钥时拒绝启动', () => {
    expect(() =>
      resolveAppConfig(env({ VITE_API_ENCRYPT: 'true' }), 'development'),
    ).toThrow('启用接口加密时必须配置');
    expect(() =>
      resolveAppConfig(
        env({ VITE_API_ENCRYPT: 'true', VITE_RSA_PUBLIC_KEY: 'public' }),
        'development',
      ),
    ).toThrow('启用接口加密时必须配置');
  });

  it('密钥成对配置时保留加密开关与密钥', () => {
    const config = resolveAppConfig(
      env({
        VITE_API_ENCRYPT: 'true',
        VITE_RSA_PRIVATE_KEY: 'private',
        VITE_RSA_PUBLIC_KEY: 'public',
      }),
      'development',
    );
    expect(config.enableEncryption).toBe(true);
    expect(config.privateKey).toBe('private');
    expect(config.publicKey).toBe('public');
  });
});
