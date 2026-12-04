import { describe, expect, it } from 'vitest';

import { getLocaleMessages, resolveLocaleMessage } from '../index';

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

  it('未命中的键返回 undefined 交由调用方兜底', () => {
    expect(
      resolveLocaleMessage(undefined, 'ui.actionMessage.operationFailed'),
    ).toBeUndefined();
    expect(
      resolveLocaleMessage({ ui: {} }, 'ui.actionMessage.operationFailed'),
    ).toBeUndefined();
  });
});
