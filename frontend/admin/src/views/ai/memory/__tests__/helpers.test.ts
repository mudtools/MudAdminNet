import dayjs from 'dayjs';

import { describe, expect, it } from 'vitest';

import {
  buildCreatePayload,
  buildUpdatePayload,
  formatExpireTime,
  isExpireTimeInFuture,
  memoryStatusMeta,
  memoryTypeLabelKey,
  resolveMemoryStatus,
} from '../helpers';

describe('记忆治理 helpers', () => {
  it('状态三态：有效 / 已过期 / 已停用', () => {
    expect(
      resolveMemoryStatus({ isEnabled: true, isExpired: false, status: '0' }),
    ).toBe('active');
    expect(
      resolveMemoryStatus({ isEnabled: true, isExpired: true, status: '0' }),
    ).toBe('expired');
    expect(
      resolveMemoryStatus({ isEnabled: false, isExpired: false, status: '1' }),
    ).toBe('disabled');
  });

  it('派生字段缺失时以 status 兜底', () => {
    expect(
      resolveMemoryStatus({
        isEnabled: undefined as unknown as boolean,
        isExpired: undefined as unknown as boolean,
        status: '1',
      }),
    ).toBe('disabled');
  });

  it('状态 meta 给出 Tag 颜色与 i18n 键', () => {
    const meta = memoryStatusMeta({
      isEnabled: true,
      isExpired: true,
      status: '0',
    });
    expect(meta.status).toBe('expired');
    expect(meta.color).toBe('orange');
    expect(meta.labelKey).toBe('pages.ai.memory.statusExpired');
  });

  it('过期展示：空回落长期、时间格式化（去机器串）', () => {
    expect(formatExpireTime(null, '长期')).toBe('长期');
    const text = formatExpireTime('2030-01-01T12:00:00Z', '长期');
    expect(text.startsWith('2030-01-01')).toBe(true);
    expect(text).not.toContain('T');
    expect(text).not.toContain('Z');
  });

  it('过期时间必须晚于当前', () => {
    expect(isExpireTimeInFuture(null)).toBe(true);
    expect(isExpireTimeInFuture(dayjs().add(1, 'day'))).toBe(true);
    expect(isExpireTimeInFuture(dayjs().subtract(1, 'day'))).toBe(false);
  });

  it('新增 payload：trim、关键词归一、时间转 UTC ISO', () => {
    const expire = dayjs('2030-01-01 00:00:00');
    const payload = buildCreatePayload({
      content: '  内容  ',
      expireTime: expire,
      importance: 7,
      keywords: ' a , b ',
      memoryType: 'fact',
    });
    expect(payload.content).toBe('内容');
    expect(payload.keywords).toBe('a , b');
    expect(payload.importance).toBe(7);
    expect(payload.memoryType).toBe('fact');
    expect(payload.expireTime).toBe(expire.toISOString());
  });

  it('更正 payload：不含 memoryType，空关键词归一 null', () => {
    const payload = buildUpdatePayload({
      content: '内容',
      expireTime: null,
      importance: 3,
      keywords: '   ',
      memoryType: 'fact',
    });
    expect('memoryType' in payload).toBe(false);
    expect(payload.keywords).toBeNull();
    expect(payload.expireTime).toBeNull();
  });

  it('类型键映射（未知回落 other）', () => {
    expect(memoryTypeLabelKey('fact')).toBe('pages.ai.memory.typeFact');
    expect(memoryTypeLabelKey('unknown' as never)).toBe(
      'pages.ai.memory.typeOther',
    );
  });
});