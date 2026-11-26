import dayjs from 'dayjs';
import { afterAll, beforeAll, describe, expect, it, vi } from 'vitest';

import {
  dateCell,
  dayCell,
  formatDate,
  formatDateTime,
  isDate,
  isDayjsObject,
  parseDate,
  toDayRangeParam,
  toIsoString,
} from '../date';

// 固定测试时区，避免断言随运行机器变化（docs/datetime-utc-remediation-plan.md §3.7）
beforeAll(() => vi.stubEnv('TZ', 'Asia/Shanghai'));
afterAll(() => vi.unstubAllEnvs());

describe('dateUtils', () => {
  const sampleISO = '2024-10-30T12:34:56Z';

  // ===============================
  // parseDate
  // ===============================
  describe('parseDate', () => {
    it('带 Z 的输入应按时刻解析（不受服务器时区影响）', () => {
      expect(parseDate(sampleISO)?.valueOf()).toBe(
        Date.UTC(2024, 9, 30, 12, 34, 56),
      );
    });

    it('带偏移的输入应换算为同一时刻', () => {
      expect(parseDate('2026-11-19T10:00:00+08:00')?.valueOf()).toBe(
        Date.UTC(2026, 10, 19, 2, 0, 0),
      );
    });

    it('无偏移输入应保持浮空墙上时间', () => {
      const parsed = parseDate('2026-11-19T02:00:00');
      expect(parsed?.format('YYYY-MM-DD HH:mm:ss')).toBe('2026-11-19 02:00:00');
    });

    it('空值与非法值返回 undefined', () => {
      expect(parseDate(undefined)).toBeUndefined();
      expect(parseDate('')).toBeUndefined();
      expect(parseDate('not-a-date')).toBeUndefined();
    });
  });

  // ===============================
  // formatDate / formatDateTime
  // ===============================
  describe('formatDate', () => {
    it('应按指定格式输出', () => {
      expect(formatDate('2026-11-19', 'YYYY/MM/DD')).toBe('2026/11/19');
    });

    it('浮空日期不应串天', () => {
      expect(formatDate('2026-11-19T00:00:00')).toBe('2026-11-19');
    });

    it('非法值返回空串', () => {
      expect(formatDate('not-a-date')).toBe('');
    });

    it('UTC 时刻应按浏览器时区展示（+8 小时）', () => {
      expect(formatDateTime('2024-10-30T12:34:56Z')).toBe(
        '2024-10-30 20:34:56',
      );
    });

    it('dateCell/dayCell 供 vxe 列直接使用', () => {
      expect(dateCell({ cellValue: '2026-11-19T02:03:04Z' })).toBe(
        '2026-11-19 10:03:04',
      );
      expect(dayCell({ cellValue: '2026-11-19' })).toBe('2026-11-19');
    });

    it('America/New_York 下 UTC 输入不串天且日历日期保持原值', () => {
      vi.stubEnv('TZ', 'America/New_York');
      try {
        expect(dateCell({ cellValue: '2026-11-19T02:03:04Z' })).toBe(
          '2026-11-18 21:03:04',
        );
        expect(formatDate('2026-11-19T00:00:00')).toBe('2026-11-19');
      } finally {
        vi.stubEnv('TZ', 'Asia/Shanghai');
      }
    });
  });

  describe('formatDateTime', () => {
    it('应输出完整日期时间', () => {
      expect(formatDateTime('2026-11-19T02:03:04')).toBe('2026-11-19 02:03:04');
    });
  });

  // ===============================
  // 提交/查询参数
  // ===============================
  describe('toIsoString', () => {
    it('应输出带 Z 的 UTC 时刻', () => {
      expect(toIsoString('2026-11-19T02:00:00Z')).toBe(
        '2026-11-19T02:00:00.000Z',
      );
    });
  });

  describe('toDayRangeParam', () => {
    it('起止应为当日/次日 00:00，构成半开区间', () => {
      const range = toDayRangeParam([dayjs('2026-11-19'), dayjs('2026-11-19')]);
      expect(range.beginTime).toBe('2026-11-18T16:00:00.000Z');
      expect(range.endTime).toBe('2026-11-19T16:00:00.000Z');
      expect(
        Date.parse(range.endTime ?? '') - Date.parse(range.beginTime ?? ''),
      ).toBe(24 * 60 * 60 * 1000);
    });

    it('空区间返回空对象', () => {
      expect(toDayRangeParam(null)).toEqual({});
    });
  });

  // ===============================
  // isDate / isDayjsObject
  // ===============================
  describe('类型判断', () => {
    it('isDate 仅识别 Date', () => {
      expect(isDate(new Date())).toBe(true);
      expect(isDate('2024-10-30')).toBe(false);
      expect(isDate(null)).toBe(false);
    });

    it('isDayjsObject 仅识别 dayjs', () => {
      expect(isDayjsObject(dayjs())).toBe(true);
      expect(isDayjsObject(new Date())).toBe(false);
      expect(isDayjsObject('string')).toBe(false);
    });
  });
});
