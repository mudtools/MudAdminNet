import { describe, expect, it, vi } from 'vitest';

import {
  createPlatformErrorHandler,
  LOGIN_NOTICE_MESSAGES,
} from '../platform-error-handler';

function createContext() {
  return {
    forbidden: vi.fn(),
    notify: vi.fn(),
    signOut: vi.fn(),
  };
}

describe('平台错误码行为映射', () => {
  it('会话被撤销：清会话并回登录页（expired）', () => {
    const context = createContext();
    const handler = createPlatformErrorHandler(context);

    expect(handler({ kind: 'clearSession' })).toBe(true);
    expect(context.signOut).toHaveBeenCalledWith('expired');
    expect(context.notify).not.toHaveBeenCalled();
  });

  it('客户端停用：清会话并回登录页（maintenance）', () => {
    const context = createContext();
    const handler = createPlatformErrorHandler(context);

    expect(handler({ kind: 'maintenance' })).toBe(true);
    expect(context.signOut).toHaveBeenCalledWith('maintenance');
  });

  it('版本过低：清会话并回登录页（upgrade）', () => {
    const context = createContext();
    const handler = createPlatformErrorHandler(context);

    expect(handler({ kind: 'upgrade' })).toBe(true);
    expect(context.signOut).toHaveBeenCalledWith('upgrade');
  });

  it('域不匹配：只跳 403，不动会话', () => {
    const context = createContext();
    const handler = createPlatformErrorHandler(context);

    expect(handler({ kind: 'forbidden' })).toBe(true);
    expect(context.forbidden).toHaveBeenCalledOnce();
    expect(context.signOut).not.toHaveBeenCalled();
  });

  it('入口无权限：停留在原页并提示', () => {
    const context = createContext();
    const handler = createPlatformErrorHandler(context);

    expect(handler({ kind: 'stay', message: '无权进入' })).toBe(true);
    expect(context.notify).toHaveBeenCalledWith('无权进入');
    expect(context.signOut).not.toHaveBeenCalled();
  });

  it('登录页提示文案与后端错误码一一对应', () => {
    expect(Object.keys(LOGIN_NOTICE_MESSAGES).sort()).toEqual([
      'expired',
      'maintenance',
      'upgrade',
    ]);
    for (const message of Object.values(LOGIN_NOTICE_MESSAGES)) {
      expect(message.length).toBeGreaterThan(0);
    }
  });
});
