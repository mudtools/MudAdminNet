import { beforeEach, describe, expect, it, vi } from 'vitest';

import { columns } from '../data';

const dateCellCalls = vi.hoisted(() => [] as unknown[]);

vi.mock('@mud/foundation', () => ({
  dateCell: ({ cellValue }: { cellValue?: unknown }) => {
    dateCellCalls.push(cellValue);
    return 'FORMATTED';
  },
}));

vi.mock('@/utils/render', () => ({
  renderBrowserIcon: () => null,
  renderOsIcon: () => null,
}));

type LoginTimeFormatter = (params: {
  cellValue?: null | number | string;
}) => string;

function loginTimeFormatter(): LoginTimeFormatter {
  const column = (columns ?? []).find((item) => item?.field === 'loginTime');
  const formatter = column?.formatter;
  if (typeof formatter !== 'function') {
    throw new Error('登录时间列缺少 formatter');
  }
  return formatter as LoginTimeFormatter;
}

describe('在线用户列定义', () => {
  beforeEach(() => {
    dateCellCalls.length = 0;
  });

  it('登录时间为毫秒时间戳字符串时按数字解析', () => {
    const result = loginTimeFormatter()({ cellValue: '1795325906138' });

    expect(result).toBe('FORMATTED');
    expect(dateCellCalls.at(-1)).toBe(1795325906138);
  });

  it('登录时间为 ISO 字符串时保持原样解析', () => {
    loginTimeFormatter()({ cellValue: '2026-01-01T08:00:00Z' });

    expect(dateCellCalls.at(-1)).toBe('2026-01-01T08:00:00Z');
  });

  it('登录时间为数字时原样透传', () => {
    loginTimeFormatter()({ cellValue: 1795325906138 });

    expect(dateCellCalls.at(-1)).toBe(1795325906138);
  });

  it.each([undefined, null, ''])('登录时间空值 %s 返回空串', (cellValue) => {
    const result = loginTimeFormatter()({ cellValue });

    expect(result).toBe('');
    expect(dateCellCalls).toHaveLength(0);
  });

  it('当前会话列由两端共用且按 isCurrent 渲染', () => {
    const column = (columns ?? []).find((item) => item?.field === 'isCurrent');

    expect(column).toBeDefined();
    expect(column?.slots?.default).toBe('current');
  });
});
