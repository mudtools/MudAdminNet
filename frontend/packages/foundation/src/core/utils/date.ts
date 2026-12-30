import type { Dayjs } from 'dayjs';

import dayjs from 'dayjs';

/**
 * 服务端时间解析与展示（docs/需求说明-01-系统基础设施.md）：
 * - 带偏移（Z / +08:00）→ dayjs 解析为时刻，展示时自动转为**浏览器时区**；
 * - 无偏移（日历日期/浮空值）→ 按墙上时间原样展示，不做时区换算；
 * - 提交时刻统一用 `toISOString()`（UTC，无歧义）。
 */

export type FormatDate = Date | Dayjs | number | string;

type Format =
  | 'HH'
  | 'HH:mm'
  | 'HH:mm:ss'
  | 'YYYY'
  | 'YYYY-MM'
  | 'YYYY-MM-DD'
  | 'YYYY-MM-DD HH'
  | 'YYYY-MM-DD HH:mm'
  | 'YYYY-MM-DD HH:mm:ss'
  | (string & {});

/** 解析为 dayjs；空值与非法值返回 undefined */
export function parseDate(time?: FormatDate | null): Dayjs | undefined {
  if (time === undefined || time === null || time === '') {
    return undefined;
  }
  const date = dayjs.isDayjs(time) ? time : dayjs(time);
  return date.isValid() ? date : undefined;
}

/** 按格式展示；空值与非法值返回空串 */
export function formatDate(
  time?: FormatDate | null,
  format: Format = 'YYYY-MM-DD',
) {
  return parseDate(time)?.format(format) ?? '';
}

export function formatDateTime(time?: FormatDate | null) {
  return formatDate(time, 'YYYY-MM-DD HH:mm:ss');
}

/** 分钟精度展示（列表 / 消息统一口径）；空值与非法值返回空串 */
export function formatMinute(time?: FormatDate | null) {
  return formatDate(time, 'YYYY-MM-DD HH:mm');
}

/** vxe 列格式化：完整时间 */
export function dateCell({ cellValue }: { cellValue?: FormatDate | null }) {
  return formatDateTime(cellValue);
}

/** vxe 列格式化：仅日期 */
export function dayCell({ cellValue }: { cellValue?: FormatDate | null }) {
  return formatDate(cellValue);
}

/** 提交给服务端的时刻（UTC ISO 8601，带 Z） */
export function toIsoString(time?: FormatDate | null) {
  return parseDate(time)?.toISOString();
}

/** 日期区间 → 查询参数（半开区间：起=当日 00:00，止=次日 00:00） */
export function toDayRangeParam(range?: [FormatDate, FormatDate] | null) {
  if (!range?.[0] || !range?.[1]) {
    return {};
  }
  const begin = dayjs(range[0]).startOf('day');
  const end = dayjs(range[1]).startOf('day').add(1, 'day');
  return { beginTime: begin.toISOString(), endTime: end.toISOString() };
}

export function isDate(value: any): value is Date {
  return value instanceof Date;
}

export function isDayjsObject(value: any): value is Dayjs {
  return dayjs.isDayjs(value);
}
