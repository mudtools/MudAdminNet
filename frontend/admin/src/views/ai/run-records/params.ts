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
    if (value === undefined || value === null) {
      continue;
    }
    if (typeof value === 'string') {
      const trimmed = value.trim();
      if (trimmed === '') {
        continue;
      }
      result[key] = trimmed;
      continue;
    }
    result[key] = value;
  }
  // 未选日期时 toDayRangeParam 返回空对象，不写入 undefined 键，保持查询串干净
  const range = toDayRangeParam(values.runDate);
  if (range.beginTime) {
    result.beginUtc = range.beginTime;
  }
  if (range.endTime) {
    result.endExclusiveUtc = range.endTime;
  }
  return result;
}
