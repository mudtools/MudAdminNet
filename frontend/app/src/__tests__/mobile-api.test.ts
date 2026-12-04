import type { PushTokenPayload } from '@/types/mobile';
import type { ApplicationRuntime } from '@mud/core';

import {
  completeMobileTask,
  createMobileApi,
  mapMobileMessage,
  transferMobileTask,
} from '@/api/client';
import { APP_CLIENT_ID } from '@/config';
import { describe, expect, it, vi } from 'vitest';

function createClient() {
  const client = {
    delete: vi.fn(),
    get: vi.fn(),
    post: vi.fn(),
    put: vi.fn(),
  };
  return {
    api: createMobileApi(client as unknown as ApplicationRuntime['http']),
    client,
  };
}

describe('移动端 API 契约', () => {
  it('登录请求携带验证码标识且不发送访问令牌', async () => {
    const { api, client } = createClient();
    client.post.mockResolvedValue({
      access_token: 'access',
      client_id: APP_CLIENT_ID,
      expire_in: 3600,
      refresh_expire_in: 7200,
      refresh_token: 'refresh',
    });

    await api.login(
      {
        code: '123456',
        password: 'test-password',
        username: 'tester',
        uuid: 'captcha-id',
      },
      'device-id',
    );

    expect(client.post).toHaveBeenCalledWith(
      '/auth/login',
      expect.objectContaining({
        clientId: APP_CLIENT_ID,
        code: '123456',
        deviceId: 'device-id',
        uuid: 'captcha-id',
      }),
      expect.objectContaining({
        skipUnauthorizedHandler: true,
        withToken: false,
      }),
    );
  });

  it('读取公开验证码时不触发全局未登录处理', async () => {
    const { api, client } = createClient();
    client.get.mockResolvedValue({
      captchaEnabled: false,
      img: '',
      uuid: 'captcha-id',
    });

    await api.captcha();

    expect(client.get).toHaveBeenCalledWith('/auth/code', {
      errorMessageMode: 'none',
      skipUnauthorizedHandler: true,
      withToken: false,
    });
  });

  it('可发起流程列表保持定义与表单雪花 ID 为字符串', async () => {
    const { api, client } = createClient();
    client.get.mockResolvedValue([
      {
        definitionId: '1761400000000020001',
        flowCode: 'demo_leave',
        flowName: '请假申请',
        formId: '1761400000000020002',
        formType: 0,
      },
      {
        definitionId: '1761400000000020003',
        flowCode: 'business',
        flowName: '业务申请',
        formId: null,
        formPath: '/business/start',
        formType: 1,
      },
    ]);

    const rows = await api.listStartable();

    expect(client.get).toHaveBeenCalledWith('/workflow/form/startable');
    expect(rows.map((row) => row.definitionId)).toEqual([
      '1761400000000020001',
      '1761400000000020003',
    ]);
    expect(rows[0]?.formId).toBe('1761400000000020002');
    expect(rows[1]?.formId).toBeNull();
  });

  it('按消息盒子字段映射分类、内容与未读状态', async () => {
    const { api, client } = createClient();
    client.get.mockResolvedValue({
      hasMore: true,
      list: [
        {
          category: 'workflow',
          content: '<p>请审批</p>',
          createTime: '2026-11-27T10:00:00Z',
          isRead: false,
          message: '请审批',
          messageId: '9007199254740993',
          path: '/tasks/wait/42',
          title: '待办提醒',
          type: 'workflow',
        },
      ],
      unreadCount: 3,
    });

    const page = await api.messages({
      category: 'workflow',
      pageNum: 2,
      pageSize: 20,
    });

    expect(client.get).toHaveBeenCalledWith('/resource/message/box', {
      params: { category: 'workflow', pageNum: 2, pageSize: 20 },
    });
    expect(page.hasMore).toBe(true);
    expect(page.unreadCount).toBe(3);
    expect(page.items[0]).toEqual({
      category: 'workflow',
      content: '<p>请审批</p>',
      createTime: '2026-11-27T10:00:00Z',
      isRead: false,
      message: '请审批',
      messageId: '9007199254740993',
      path: '/tasks/wait/42',
      title: '待办提醒',
      type: 'workflow',
    });
  });

  it('未知消息分类安全归入通知分类', () => {
    expect(
      mapMobileMessage({ category: 'unexpected', messageId: '1' }).category,
    ).toBe('notice');
  });

  it('消息已读使用 PUT 接口并返回服务端 bool', async () => {
    const { api, client } = createClient();
    client.put.mockResolvedValue(false);

    await expect(api.markMessageRead('9007199254740993')).resolves.toBe(false);

    expect(client.put).toHaveBeenCalledWith(
      '/resource/message/read/9007199254740993',
      undefined,
      { errorMessageMode: 'none' },
    );
    expect(client.post).not.toHaveBeenCalled();
  });

  it('登出跳过全局 401 处理并关闭自动错误提示', async () => {
    const { api, client } = createClient();
    client.post.mockResolvedValue(undefined);

    await api.logout();

    expect(client.post).toHaveBeenCalledWith('/auth/logout', undefined, {
      errorMessageMode: 'none',
      skipUnauthorizedHandler: true,
    });
  });

  it.each([
    ['approve', 'PASS'],
    ['reject', 'REJECT'],
  ] as const)(
    '在线表单%s使用 execute/handle 并携带只读办理契约',
    async (action, skipType) => {
      const { client } = createClient();
      client.post.mockResolvedValue(undefined);
      const taskId = '9007199254740993';

      await completeMobileTask(
        client as unknown as ApplicationRuntime['http'],
        {
          action,
          expectedVersion: 7,
          formCustom: 'Y',
          formPath: '9007199254740995',
          idempotencyKey: `mud-workflow:${action}:${taskId}:attempt-1`,
          message: '移动端只读办理',
          taskId,
        },
      );

      expect(client.post).toHaveBeenCalledWith(
        '/workflow/designer/execute/handle',
        { preserveFormData: true },
        {
          expectedVersion: 7,
          idempotencyKey: `mud-workflow:${action}:${taskId}:attempt-1`,
          params: {
            message: '移动端只读办理',
            skipType,
            taskId,
          },
        },
      );
    },
  );

  it('业务表单仍使用 completeTask 并发送版本与幂等头', async () => {
    const { client } = createClient();
    client.post.mockResolvedValue(undefined);

    await completeMobileTask(client as unknown as ApplicationRuntime['http'], {
      action: 'approve',
      expectedVersion: 0,
      formCustom: 'N',
      formPath: '/workflow/leave',
      idempotencyKey: 'mud-workflow:approve:42:attempt-1',
      taskId: '42',
    });

    expect(client.post).toHaveBeenCalledWith(
      '/workflow/task/completeTask',
      {
        message: undefined,
        skipType: 'PASS',
        taskId: '42',
      },
      {
        expectedVersion: 0,
        idempotencyKey: 'mud-workflow:approve:42:attempt-1',
      },
    );
  });

  it('转办仍使用 taskOperation 且不改为在线表单办理', async () => {
    const { client } = createClient();
    client.post.mockResolvedValue(undefined);

    await transferMobileTask(client as unknown as ApplicationRuntime['http'], {
      expectedVersion: 3,
      idempotencyKey: 'mud-workflow:transfer:42:attempt-1',
      message: '转办说明',
      targetUserId: '9007199254740997',
      taskId: '42',
    });

    expect(client.post).toHaveBeenCalledWith(
      '/workflow/task/taskOperation/transferTask',
      {
        message: '转办说明',
        taskId: '42',
        userId: '9007199254740997',
      },
      {
        expectedVersion: 3,
        idempotencyKey: 'mud-workflow:transfer:42:attempt-1',
      },
    );
  });

  it('设备列表与撤销复用在线监控接口并按 tokenId 操作', async () => {
    const { api, client } = createClient();
    client.get.mockResolvedValue({ rows: [], total: 0 });
    client.delete.mockResolvedValue(undefined);

    await api.devices();
    await api.revokeDevice('session-token');

    expect(client.get).toHaveBeenCalledWith('/monitor/online');
    expect(client.delete).toHaveBeenCalledWith(
      '/monitor/online/myself/session-token',
      undefined,
      { errorMessageMode: 'none' },
    );
  });

  it('设备推送令牌登记与注销发送完整 JSON 且不返回令牌', async () => {
    const { api, client } = createClient();
    const payload: PushTokenPayload = {
      appVersion: '1.0.0',
      deviceId: '9007199254740993',
      deviceName: '测试手机',
      osName: 'Android',
      osVersion: '15',
      platform: 'android',
      pushToken: 'native-push-token',
    };
    client.put.mockResolvedValue({ pushToken: 'response-push-token' });
    client.delete.mockResolvedValue({ pushToken: 'response-push-token' });

    await expect(api.registerPushToken(payload)).resolves.toBeUndefined();
    await expect(api.unregisterPushToken(payload)).resolves.toBeUndefined();

    expect(client.put).toHaveBeenCalledWith(
      '/monitor/online/myself/push-token',
      payload,
      { errorMessageMode: 'none' },
    );
    expect(client.delete).toHaveBeenCalledWith(
      '/monitor/online/myself/push-token',
      payload,
      { errorMessageMode: 'none', skipUnauthorizedHandler: true },
    );
  });

  it('未读总数汇总通知、系统和流程三个消息盒子', async () => {
    const { api, client } = createClient();
    client.get
      .mockResolvedValueOnce({ hasMore: false, list: [], unreadCount: 2 })
      .mockResolvedValueOnce({ hasMore: false, list: [], unreadCount: 1 })
      .mockResolvedValueOnce({ hasMore: false, list: [], unreadCount: '4' });

    await expect(api.unreadMessages()).resolves.toBe(7);
    expect(client.get).toHaveBeenCalledTimes(3);
    expect(client.get.mock.calls.map(([path]) => path)).toEqual([
      '/resource/message/box',
      '/resource/message/box',
      '/resource/message/box',
    ]);
  });
});
