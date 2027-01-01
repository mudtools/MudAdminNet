import { beforeEach, describe, expect, it, vi } from 'vitest';

import { toRunRecordParams } from '../params';

const range = vi.hoisted(() => ({
  beginTime: '2026-01-01T16:00:00.000Z',
  endTime: '2026-01-02T16:00:00.000Z',
}));

const foundation = vi.hoisted(() => ({
  toDayRangeParam: vi.fn(),
}));

vi.mock('@mud/foundation', () => ({
  toDayRangeParam: foundation.toDayRangeParam,
}));

beforeEach(() => {
  vi.clearAllMocks();
  foundation.toDayRangeParam.mockImplementation((value: unknown) =>
    value ? range : {},
  );
});

describe('toRunRecordParams', () => {
  it('去掉空值与日期字段并把区间转成半开区间参数', () => {
    const result = toRunRecordParams({
      agentId: '',
      empty: null,
      jobId: ' 5001 ',
      keyword: '  张三  ',
      runDate: ['a', 'b'],
      status: 'Failed',
      untouched: undefined,
    });

    expect(result).toEqual({
      beginUtc: range.beginTime,
      endExclusiveUtc: range.endTime,
      jobId: '5001',
      keyword: '张三',
      status: 'Failed',
    });
    expect(foundation.toDayRangeParam).toHaveBeenCalledWith(['a', 'b']);
  });

  it('纯空白字符串按空值丢弃', () => {
    const result = toRunRecordParams({ keyword: '   ', runDate: null });

    expect(result).toEqual({});
  });

  it('未选日期时不写入区间参数键', () => {
    const result = toRunRecordParams({ agentId: ' 12 ' });

    expect(result).toEqual({ agentId: '12' });
    expect(Object.keys(result)).not.toContain('beginUtc');
    expect(Object.keys(result)).not.toContain('endExclusiveUtc');
  });
});
