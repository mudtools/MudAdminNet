import type { AlovaInstanceType } from '@mud/contracts/http';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import { createAuthEntryApi, isClientVersionSupported } from '../auth-entry.js';

const { post } = vi.hoisted(() => ({ post: vi.fn() }));

function createClient() {
  return { post } as unknown as AlovaInstanceType;
}

describe('createAuthEntryApi', () => {
  beforeEach(() => post.mockReset());

  it('公开配置不携带令牌', async () => {
    const api = createAuthEntryApi(createClient());
    const body = { clientId: 'mud-admin-2026', deviceType: 'web' };

    await api.getConfig(body);

    expect(post).toHaveBeenCalledWith('/auth/entry/config', body, {
      errorMessageMode: 'none',
      skipUnauthorizedHandler: true,
      withToken: false,
    });
  });

  it('票据签发使用当前登录会话', async () => {
    const api = createAuthEntryApi(createClient());
    const body = {
      clientVersion: '1.0.0',
      deviceId: 'web-device',
      targetClientId: 'mud-biz-2026',
    };

    await api.issueTicket(body);

    expect(post).toHaveBeenCalledWith('/auth/entry/ticket', body, {
      errorMessageMode: 'none',
    });
  });

  it('票据兑换匿名提交且不放入 URL', async () => {
    const api = createAuthEntryApi(createClient());
    const body = {
      clientVersion: '1.0.0',
      deviceId: 'web-device',
      targetClientId: 'mud-biz-2026',
      ticket: 'one-time-ticket',
    };

    await api.exchange(body);

    expect(post).toHaveBeenCalledWith('/auth/entry/exchange', body, {
      errorMessageMode: 'none',
      skipUnauthorizedHandler: true,
      withToken: false,
    });
  });
});

describe('isClientVersionSupported', () => {
  it.each([
    ['1.0.0', null, true],
    ['1.0.0', '1.0.0', true],
    ['1.0.1', '1.0.0', true],
    ['1.1.0', '1.0.9', true],
    ['1.0.0', '1.0.1', false],
    ['1.0', '1.0.0', true],
    ['1.0.0-beta.1', '1.0.0', true],
    ['invalid', '1.0.0', false],
    ['1.0.0', 'invalid', false],
  ])('比较 %s 与最低版本 %s', (current, minimum, expected) => {
    expect(isClientVersionSupported(current, minimum)).toBe(expected);
  });
});
