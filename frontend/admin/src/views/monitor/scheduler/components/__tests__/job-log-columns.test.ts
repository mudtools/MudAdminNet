import { describe, expect, it, vi } from 'vitest';

import { columns } from '../job-log-columns';

vi.mock('@/constants', () => ({
  DictEnum: { SYS_COMMON_STATUS: 'sys_common_status' },
}));
vi.mock('@/utils', () => ({ dateCell: () => '' }));
vi.mock('@/utils/render', () => ({ renderDict: () => () => null }));

function columnOf(field: string) {
  const column = (columns as any[]).find((item) => item.field === field);
  if (!column) {
    throw new Error(`缺少列 ${field}`);
  }
  return column;
}

describe('执行历史列配置', () => {
  it('日志类型区分 misfire 补偿与普通执行', () => {
    const format = columnOf('logType').formatter;

    expect(format({ cellValue: 'misfire' })).toBe('misfire 补偿');
    expect(format({ cellValue: 'execution' })).toBe('执行');
    // 历史数据缺省 log_type 时按普通执行展示
    expect(format({ cellValue: undefined })).toBe('执行');
  });

  it('执行耗时带毫秒单位', () => {
    expect(columnOf('costTime').formatter({ cellValue: 15 })).toBe('15 ms');
  });
});
