import { describe, expect, it } from 'vitest';

import {
  buildSkillListQuery,
  diffLines,
  displayTime,
  formatBytes,
  shortSha256,
} from '../helpers';

describe('AI 技能辅助函数', () => {
  it('列表查询把关键字映射为 name、空值不下发并透传跨天 params', () => {
    expect(
      buildSkillListQuery(
        {
          keyword: '  report ',
          params: { beginTime: '2026-01-01', endTime: '2026-02-01' },
          status: '0',
        },
        { pageNum: 2, pageSize: 20 },
      ),
    ).toEqual({
      name: 'report',
      pageNum: 2,
      pageSize: 20,
      params: { beginTime: '2026-01-01', endTime: '2026-02-01' },
      status: '0',
    });

    expect(
      buildSkillListQuery(
        { keyword: '   ', params: {}, status: '' },
        { pageNum: 1, pageSize: 10 },
      ),
    ).toEqual({ pageNum: 1, pageSize: 10 });
  });

  it('行级差异标出新增、删除与未变化行', () => {
    expect(diffLines('a\nb\nc', 'a\nc\nd')).toEqual([
      { text: 'a', type: 'same' },
      { text: 'b', type: 'remove' },
      { text: 'c', type: 'same' },
      { text: 'd', type: 'add' },
    ]);
  });

  it('字节与摘要与时间展示口径统一', () => {
    expect(formatBytes(undefined)).toBe('-');
    expect(formatBytes(0)).toBe('0 B');
    expect(formatBytes(2048)).toBe('2.0 KB');
    expect(formatBytes(2 * 1024 * 1024)).toBe('2.0 MB');
    expect(shortSha256('0123456789abcdef')).toBe('01234567…');
    expect(shortSha256('')).toBe('-');
    expect(displayTime(null, '2026-01-01 10:00:00')).toBe(
      '2026-01-01 10:00:00',
    );
    expect(displayTime('2026-02-01 10:00:00', '2026-01-01')).toBe(
      '2026-02-01 10:00:00',
    );
  });
});
