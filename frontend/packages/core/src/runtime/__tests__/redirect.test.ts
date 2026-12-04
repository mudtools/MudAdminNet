import { describe, expect, it } from 'vitest';

import { createAppNamespace, resolveAppEnvironment } from '../namespace';
import { resolveSafeRedirect } from '../redirect';

describe('createAppNamespace', () => {
  it('拼接 base-version-env', () => {
    expect(createAppNamespace('mud-admin', '1.2.3', 'prod')).toBe(
      'mud-admin-1.2.3-prod',
    );
  });

  it('环境后缀区分 dev/test/prod', () => {
    expect(resolveAppEnvironment(false, 'development')).toBe('dev');
    expect(resolveAppEnvironment(false, 'test')).toBe('test');
    expect(resolveAppEnvironment(true, 'production')).toBe('prod');
  });
});

describe('resolveSafeRedirect', () => {
  it('保留站内绝对路径', () => {
    expect(resolveSafeRedirect('/dashboard?tab=1', '/home')).toBe(
      '/dashboard?tab=1',
    );
  });

  it('拒绝协议相对与反斜杠', () => {
    expect(resolveSafeRedirect('//evil.com', '/home')).toBe('/home');
    expect(resolveSafeRedirect('/\\evil.com', '/home')).toBe('/home');
    expect(resolveSafeRedirect('https://evil.com', '/home')).toBe('/home');
  });

  it('拒绝控制字符', () => {
    expect(resolveSafeRedirect('/a\u0000b', '/home')).toBe('/home');
  });

  it('解码合法编码路径', () => {
    expect(resolveSafeRedirect('%2Fdashboard', '/home')).toBe('/dashboard');
  });

  it('非法编码回退', () => {
    expect(resolveSafeRedirect('%E0%A4%A', '/home')).toBe('/home');
  });
});
