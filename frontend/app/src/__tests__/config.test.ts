import type { ImportMetaEnv } from '@/env';

import { resolveAppConfig, resolveShareBaseUrl } from '@/config';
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

  it('命名空间由 env 基名与环境组成，不含版本号', () => {
    const { namespace, preferenceNamespace } = resolveAppConfig(
      env(),
      'development',
    );
    expect(namespace).toBe('mud-app-dev');
    expect(preferenceNamespace).toBe('mud-app-dev-preferences');
  });

  it('发版不改变存储命名空间，主题与令牌跨版本保留', () => {
    const { clientVersion, namespace, preferenceNamespace } = resolveAppConfig(
      env(),
      'development',
    );
    expect(clientVersion).toBeTruthy();
    expect(namespace).not.toContain(clientVersion);
    expect(preferenceNamespace).not.toContain(clientVersion);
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

  it('H5 未注入分享基址时回退管理端匿名落地页', () => {
    expect(resolveShareBaseUrl(env(), 'production')).toBe('/admin/');
  });

  it('原生未注入分享基址时按 API 域名推导管理端地址', () => {
    expect(
      resolveShareBaseUrl(
        env({ VITE_API_BASE_URL: 'https://mud.example.com/prod-api' }),
        'native',
      ),
    ).toBe('https://mud.example.com/admin/');
  });

  it('原生注入相对分享基址时拒绝启动', () => {
    expect(() =>
      resolveShareBaseUrl(env({ VITE_SHARE_BASE_URL: '/admin/' }), 'native'),
    ).toThrow('完整 HTTPS');
  });

  it('显式分享基址优先于默认值', () => {
    expect(
      resolveShareBaseUrl(
        env({ VITE_SHARE_BASE_URL: 'https://share.example.com/s/' }),
        'production',
      ),
    ).toBe('https://share.example.com/s/');
  });
});
