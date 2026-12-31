import { describe, expect, it } from 'vitest';

import {
  CORE_NAMESPACES,
  END_NAMESPACES,
  getLocaleMessages,
  resolveLocaleMessage,
} from '../index';

function flattenKeys(value: Record<string, unknown>, prefix = ''): string[] {
  return Object.entries(value).flatMap(([key, child]) => {
    const path = prefix ? `${prefix}.${key}` : key;
    return child && typeof child === 'object' && !Array.isArray(child)
      ? flattenKeys(child as Record<string, unknown>, path)
      : [path];
  });
}

describe('共享语言包', () => {
  it('按命名空间聚合 zh-CN 文案', async () => {
    const bundle = await getLocaleMessages('zh-CN');

    expect(bundle?.default.ui).toBeTruthy();
    expect(bundle?.default.http).toBeTruthy();
    expect(
      resolveLocaleMessage(
        bundle?.default,
        'ui.actionMessage.operationSuccess',
      ),
    ).toBe('操作成功');
    expect(
      resolveLocaleMessage(bundle?.default, 'ui.actionMessage.operationFailed'),
    ).toBe('操作失败');
    expect(
      resolveLocaleMessage(bundle?.default, 'ui.fallback.http.unauthorized'),
    ).toBe('登录认证过期，请重新登录后继续。');
  });

  it('zh-CN 与 en-US 的键集合保持一致', async () => {
    const [zh, en] = await Promise.all([
      getLocaleMessages('zh-CN'),
      getLocaleMessages('en-US'),
    ]);
    const zhKeys = flattenKeys(zh?.default ?? {}).sort();
    const enKeys = flattenKeys(en?.default ?? {}).sort();

    expect(enKeys).toEqual(zhKeys);
  });

  it('菜单与字典键在两个语言包中均存在', async () => {
    const [zh, en] = await Promise.all([
      getLocaleMessages('zh-CN'),
      getLocaleMessages('en-US'),
    ]);
    for (const key of [
      'menu.system.user',
      'menu.scheduler.root',
      'menu.scheduler.logs',
      'menu.tool.moduleSeed',
      'menu.ai.knowledge',
      'menu.workflow.runtime.dashboard',
      'menu.task.todo',
      'menu.document.list',
      'menu.biz.document.mine',
      'dict.sys_normal_disable.0',
      'dict.sys_yes_no.Y',
    ]) {
      expect(resolveLocaleMessage(zh?.default, key)).toBeTruthy();
      expect(resolveLocaleMessage(en?.default, key)).toBeTruthy();
    }
  });

  it('未命中的键返回 undefined 交由调用方兜底', () => {
    expect(
      resolveLocaleMessage(undefined, 'ui.actionMessage.operationFailed'),
    ).toBeUndefined();
    expect(
      resolveLocaleMessage({ ui: {} }, 'ui.actionMessage.operationFailed'),
    ).toBeUndefined();
  });

  it('按命名空间过滤时只加载命中的语言包', async () => {
    const bundle = await getLocaleMessages('zh-CN', {
      namespaces: [...CORE_NAMESPACES, ...END_NAMESPACES.app],
    });

    expect(
      resolveLocaleMessage(
        bundle?.default,
        'ui.actionMessage.operationSuccess',
      ),
    ).toBe('操作成功');
    expect(resolveLocaleMessage(bundle?.default, 'pages.common.confirm')).toBe(
      '确认',
    );
    // 管理端与业务端页面词条不应进入移动端产物
    expect(bundle?.default.pages).not.toHaveProperty('system');
    expect(bundle?.default.pages).not.toHaveProperty('home');
  });

  it('命名空间按段前缀匹配，不会误伤同前缀的其它命名空间', async () => {
    const bundle = await getLocaleMessages('zh-CN', {
      namespaces: ['pages/ai-quota'],
    });

    expect(bundle?.default.pages).toHaveProperty('ai-quota');
    expect(bundle?.default.pages).not.toHaveProperty('ai');
  });
});
