import { CLIENT_IDS } from '@mud/foundation';
import { describe, expect, it } from 'vitest';

import {
  CLIENT_PLATFORM_LABEL_KEYS,
  CLIENT_PLATFORM_OPTIONS,
  resolveClientPlatformLabel,
} from '../client-platform';

const t = (key: string) => `t:${key}`;

describe('三端平台映射', () => {
  it('内置三端映射到 pages.common 命名空间词条', () => {
    expect(CLIENT_PLATFORM_LABEL_KEYS[CLIENT_IDS.admin]).toBe(
      'pages.common.platformAdmin',
    );
    expect(CLIENT_PLATFORM_LABEL_KEYS[CLIENT_IDS.biz]).toBe(
      'pages.common.platformBiz',
    );
    expect(CLIENT_PLATFORM_LABEL_KEYS[CLIENT_IDS.app]).toBe(
      'pages.common.platformApp',
    );
  });

  it('解析平台名称：已知三端走词条，未知客户端回退原始标识，空值返回占位符', () => {
    expect(resolveClientPlatformLabel(CLIENT_IDS.admin, t)).toBe(
      't:pages.common.platformAdmin',
    );
    expect(resolveClientPlatformLabel(CLIENT_IDS.biz, t)).toBe(
      't:pages.common.platformBiz',
    );
    expect(resolveClientPlatformLabel(CLIENT_IDS.app, t)).toBe(
      't:pages.common.platformApp',
    );
    expect(resolveClientPlatformLabel('custom-client', t)).toBe(
      'custom-client',
    );
    expect(resolveClientPlatformLabel(undefined, t)).toBe('-');
    expect(resolveClientPlatformLabel('', t)).toBe('-');
  });

  it('默认翻译函数据此返回中文平台名称', () => {
    expect(resolveClientPlatformLabel(CLIENT_IDS.admin)).toBe('管理端');
    expect(resolveClientPlatformLabel(CLIENT_IDS.biz)).toBe('业务工作台');
    expect(resolveClientPlatformLabel(CLIENT_IDS.app)).toBe('移动端');
  });

  it('平台筛选选项值与 CLIENT_IDS 一一对应且标签为词条键', () => {
    expect(CLIENT_PLATFORM_OPTIONS).toEqual([
      { label: 'pages.common.platformAdmin', value: CLIENT_IDS.admin },
      { label: 'pages.common.platformBiz', value: CLIENT_IDS.biz },
      { label: 'pages.common.platformApp', value: CLIENT_IDS.app },
    ]);
  });
});
