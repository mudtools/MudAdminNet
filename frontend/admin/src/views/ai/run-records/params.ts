import { toDayRangeParam } from '@mud/foundation';

/**
 * 运行记录中心筛选值 → 后端查询参数：
 * 去掉空值（避免空串触发数字筛选绑定失败），并把日期区间转成半开 [beginUtc, endExclusiveUtc)。
 */
export function toRunRecordParams(values: Record<string, any>) {
  const result: Record<string, any> = {};
  for (const [key, value] of Object.entries(values)) {
    if (key === 'runDate') {
      continue;
    }
    if (value === undefined || value === null || value === '') {
      continue;
    }
    result[key] = typeof value === 'string' ? value.trim() : value;
  }
  const range = toDayRangeParam(values.runDate);
  result.beginUtc = range.beginTime;
  result.endExclusiveUtc = range.endTime;
  return result;
}
