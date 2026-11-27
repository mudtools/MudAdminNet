import type { NotificationMessage } from '@/api';
import type { SSEMessage } from '@/api/common';

import { describe, expect, it } from 'vitest';

import {
  getSseNotificationCategory,
  sseMessageToNotificationItem,
  toNotificationItem,
} from '../notify-mappers';

const FALLBACK = '消息';

function boxItem(
  overrides: {
    category?: NotificationMessage['category'];
    isRead?: boolean;
    messageId?: string;
    title?: string;
  } = {},
): NotificationMessage {
  return {
    category: 'system',
    createTime: '2026-11-22 10:00:00',
    isRead: false,
    message: '账号已停用',
    messageId: '9',
    source: 'backend',
    title: '系统消息',
    type: 'message',
    ...overrides,
  };
}

function sseFrame(overrides: Partial<SSEMessage> = {}): SSEMessage {
  return {
    message: '上午好，欢迎登录 MudAdmin 后台管理系统',
    messageId: '',
    source: 'backend',
    timestamp: 1763700000000,
    type: 'message',
    ...overrides,
  };
}

describe('toNotificationItem', () => {
  it('优先使用服务端标题（三个分组条目不再同质）', () => {
    const item = toNotificationItem(boxItem(), FALLBACK);

    expect(item.title).toBe('系统消息');
  });

  it('服务端标题缺失时回退到调用方传入的 i18n 文案', () => {
    const item = toNotificationItem(boxItem({ title: '' }), FALLBACK);

    expect(item.title).toBe(FALLBACK);
  });

  it('按服务端 category 落分组且已读状态以服务端为准', () => {
    const item = toNotificationItem(
      boxItem({ category: 'workflow', isRead: true, messageId: '77' }),
      FALLBACK,
    );

    expect(item.type).toBe('workflow');
    expect(item.isRead).toBe(true);
    expect(item.id).toBe('77');
  });

  it('服务端未读时保持未读', () => {
    expect(toNotificationItem(boxItem(), FALLBACK).isRead).toBe(false);
  });
});

describe('getSseNotificationCategory', () => {
  it('workflow 来源落「工作」', () => {
    expect(getSseNotificationCategory(sseFrame({ source: 'workflow' }))).toBe(
      'workflow',
    );
  });

  it('notice 类型或来源落「通知」', () => {
    expect(getSseNotificationCategory(sseFrame({ type: 'notice' }))).toBe(
      'notice',
    );
    expect(getSseNotificationCategory(sseFrame({ source: 'notice' }))).toBe(
      'notice',
    );
  });

  it('登录欢迎语（message + backend）落「消息」', () => {
    expect(getSseNotificationCategory(sseFrame())).toBe('system');
  });
});

describe('sseMessageToNotificationItem', () => {
  it('未落库帧无标题时回退「消息」，并生成时间字符串', () => {
    const item = sseMessageToNotificationItem(sseFrame(), FALLBACK);

    expect(item.title).toBe(FALLBACK);
    expect(item.type).toBe('system');
    expect(item.isRead).toBe(false);
    expect(item.date).toMatch(/^\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2}$/);
  });

  it('连续两帧无 messageId 时本地 ID 互不相同（不会互相吞掉）', () => {
    const first = sseMessageToNotificationItem(sseFrame(), FALLBACK);
    const second = sseMessageToNotificationItem(sseFrame(), FALLBACK);

    expect(String(first.id)).not.toBe(String(second.id));
  });

  it('有 messageId 时直接沿用（供去重）', () => {
    const item = sseMessageToNotificationItem(
      sseFrame({ messageId: '123' }),
      FALLBACK,
    );

    expect(item.id).toBe('123');
  });

  it('公告帧不保留跳转链接（走预览弹窗）', () => {
    const item = sseMessageToNotificationItem(
      sseFrame({ path: '/system/notice', type: 'notice' }),
      FALLBACK,
    );

    expect(item.link).toBeUndefined();
  });

  it('服务端显式标题优先', () => {
    const item = sseMessageToNotificationItem(
      sseFrame({ title: '系统消息' }),
      FALLBACK,
    );

    expect(item.title).toBe('系统消息');
  });
});
