import { describe, expect, it } from 'vitest';

import {
  parseCloseReason,
  parseDictChangedMessage,
  parsePushPayload,
  parseSseFrames,
  toDictVersionNumber,
} from '../parse';

describe('parseSseFrames', () => {
  it('解析业务消息帧并保留 id', () => {
    const { events, rest } = parseSseFrames(
      'id: 42\nevent: message\ndata: {"type":"message"}\n\n',
    );

    expect(rest).toBe('');
    expect(events).toEqual([
      { event: 'message', data: '{"type":"message"}', id: '42' },
    ]);
  });

  it('省略 event 字段时默认 message（SSE 规范）', () => {
    const { events } = parseSseFrames('data: {"type":"notice"}\n\n');

    expect(events).toHaveLength(1);
    expect(events[0]?.event).toBe('message');
  });

  it('忽略注释帧（connected/heartbeat 不产生事件）', () => {
    const { events } = parseSseFrames(': connected\n\n: heartbeat\n\n');

    expect(events).toEqual([]);
  });

  it('未收完的尾部留给下一次拼接', () => {
    const first = parseSseFrames('event: kicked\ndata: {"rea');

    expect(first.events).toEqual([]);
    expect(first.rest).toBe('event: kicked\ndata: {"rea');

    const second = parseSseFrames(`${first.rest}son":"kicked"}\n\n`);

    expect(second.events).toEqual([
      { event: 'kicked', data: '{"reason":"kicked"}', id: undefined },
    ]);
  });

  it('一次解析多帧并兼容 CRLF', () => {
    const { events } = parseSseFrames(
      'event: kicked\r\ndata: {"reason":"kicked"}\r\n\r\n' +
        'event: revoked\r\ndata: {"reason":"revoked"}\r\n\r\n',
    );

    expect(events.map((event) => event.event)).toEqual(['kicked', 'revoked']);
  });

  it('多行 data 按规范以换行拼接', () => {
    const { events } = parseSseFrames('data: line1\ndata: line2\n\n');

    expect(events[0]?.data).toBe('line1\nline2');
  });
});

describe('parsePushPayload', () => {
  it('合法业务 JSON 返回对象', () => {
    const payload = parsePushPayload(
      '{"type":"message","message":"hi","messageId":"7","timestamp":1}',
    );

    expect(payload?.message).toBe('hi');
    expect(payload?.messageId).toBe('7');
  });

  it('雪花 messageId 以字符串传输（避免 JS 精度丢失）', () => {
    const payload = parsePushPayload(
      '{"type":"message","message":"hi","messageId":"1761400000000012345","timestamp":1}',
    );

    expect(payload?.messageId).toBe('1761400000000012345');
  });

  it('历史控制帧文本返回 null 且不抛异常', () => {
    expect(parsePushPayload('kicked')).toBeNull();
    expect(parsePushPayload('revoked')).toBeNull();
  });

  it('空值与非法 JSON 返回 null', () => {
    expect(parsePushPayload(null)).toBeNull();
    expect(parsePushPayload(undefined)).toBeNull();
    expect(parsePushPayload('')).toBeNull();
    expect(parsePushPayload('{oops')).toBeNull();
  });

  it('缺少 type 的对象不算业务消息', () => {
    expect(parsePushPayload('{"message":"x"}')).toBeNull();
    expect(parsePushPayload('{"type":123}')).toBeNull();
  });
});

describe('parseCloseReason', () => {
  it('取控制帧的 reason', () => {
    expect(parseCloseReason('{"reason":"kicked"}')).toBe('kicked');
    expect(parseCloseReason('{"reason":"too-many-connections"}')).toBe(
      'too-many-connections',
    );
    expect(parseCloseReason('{"reason":"revoked"}')).toBe('revoked');
  });

  it('非 JSON / 缺字段 / 非字符串返回 undefined 且不抛', () => {
    expect(parseCloseReason('kicked')).toBeUndefined();
    expect(parseCloseReason('{oops')).toBeUndefined();
    expect(parseCloseReason('{}')).toBeUndefined();
    expect(parseCloseReason('{"reason":1}')).toBeUndefined();
    expect(parseCloseReason(null)).toBeUndefined();
    expect(parseCloseReason(undefined)).toBeUndefined();
  });
});

describe('parseDictChangedMessage', () => {
  it('仅保留字符串类型的字典类型并保留原始版本号字符串', () => {
    expect(
      parseDictChangedMessage(
        '{"types":["sys_user_sex",1,null,"sys_status"],"version":"12"}',
      ),
    ).toEqual({ types: ['sys_user_sex', 'sys_status'], version: '12' });
  });

  it('缺 types 数组或非法 JSON 返回 null，版本缺失按空串', () => {
    expect(parseDictChangedMessage('{"version":"1"}')).toBeNull();
    expect(parseDictChangedMessage('{"types":"x"}')).toBeNull();
    expect(parseDictChangedMessage('{oops')).toBeNull();
    expect(parseDictChangedMessage(null)).toBeNull();
    expect(parseDictChangedMessage('{"types":[]}')).toEqual({
      types: [],
      version: '',
    });
  });
});

describe('toDictVersionNumber', () => {
  it('数字字符串转数值，空串与非数字视为缺失', () => {
    expect(toDictVersionNumber('12')).toBe(12);
    expect(toDictVersionNumber('')).toBeUndefined();
    expect(toDictVersionNumber('abc')).toBeUndefined();
    expect(toDictVersionNumber(null)).toBeUndefined();
    expect(toDictVersionNumber(undefined)).toBeUndefined();
  });
});
