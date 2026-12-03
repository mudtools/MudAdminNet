import type { StartableDefinition } from '../runtime-types.js';

import { describe, expect, it } from 'vitest';

import {
  groupStartables,
  matchStartable,
  normalizeStartIconName,
  rankFrequentStartables,
  resolveStartColor,
  segmentText,
  START_COLOR_PALETTE,
  START_DEFAULT_ICON,
  START_UNCATEGORIZED,
} from '../start-presentation.js';

function item(
  definitionId: string,
  patch: Partial<StartableDefinition> = {},
): StartableDefinition {
  return {
    definitionId,
    flowCode: `code_${definitionId}`,
    flowName: `流程${definitionId}`,
    formType: 0,
    ...patch,
  };
}

describe('发起页展示（纯函数）', () => {
  it('图标为 Iconify 命名：空值或格式非法回退默认图标', () => {
    expect(normalizeStartIconName('mdi:file-word-outline')).toBe(
      'mdi:file-word-outline',
    );
    expect(normalizeStartIconName('  lucide:bot  ')).toBe('lucide:bot');
    expect(normalizeStartIconName('leave')).toBe(START_DEFAULT_ICON);
    expect(normalizeStartIconName('MDI:apps')).toBe(START_DEFAULT_ICON);
    expect(normalizeStartIconName('mdi:')).toBe(START_DEFAULT_ICON);
    expect(normalizeStartIconName(null)).toBe(START_DEFAULT_ICON);
  });

  it('定义色优先，否则按分类散列且同分类同色', () => {
    expect(resolveStartColor({ ...item('1'), color: '#AABBCC' })).toBe(
      '#AABBCC',
    );
    const first = resolveStartColor({ ...item('1'), category: '77' });
    const second = resolveStartColor({ ...item('2'), category: '77' });
    expect(first).toBe(second);
    expect(START_COLOR_PALETTE).toContain(first);
  });

  it('搜索命中流程名、表单名、编码与分类名', () => {
    const target = item('1', {
      categoryName: '人事类',
      flowCode: 'leave_flow',
      flowName: '请假申请',
      formName: '请假单',
    });
    expect(matchStartable(target, '请假')).toBe(true);
    expect(matchStartable(target, 'leave_flow')).toBe(true);
    expect(matchStartable(target, '人事')).toBe(true);
    expect(matchStartable(target, '差旅')).toBe(false);
    expect(matchStartable(target, '   ')).toBe(true);
  });

  it('高亮分段不返回 HTML', () => {
    expect(segmentText('请假申请', '请假')).toEqual([
      { hit: true, text: '请假' },
      { hit: false, text: '申请' },
    ]);
  });

  it('分类分组保持服务端顺序且未分类置底', () => {
    const sections = groupStartables([
      item('1', { categoryName: '财务' }),
      item('2', { categoryName: '人事' }),
      item('3'),
    ]);
    expect(sections.map((section) => section.title)).toEqual([
      '财务',
      '人事',
      START_UNCATEGORIZED,
    ]);
  });

  it('常用排序：服务端计数优先，本地记录只做兜底', () => {
    const items = [
      item('1', { usageCount: 2, lastStartAt: '2026-01-01T00:00:00Z' }),
      item('2', { usageCount: 5, lastStartAt: '2026-01-02T00:00:00Z' }),
      item('3'),
    ];
    const ranked = rankFrequentStartables(items, {
      '3': { count: 9, lastAt: Date.parse('2026-02-01T00:00:00Z') },
    });
    expect(ranked.map((entry) => entry.definitionId)).toEqual(['3', '2', '1']);
  });

  it('常用排序可保留未使用流程（工作台固定前 N 条）', () => {
    const items = [item('1'), item('2')];
    expect(rankFrequentStartables(items, {}, 6)).toEqual([]);
    expect(
      rankFrequentStartables(items, {}, 6, true).map(
        (entry) => entry.definitionId,
      ),
    ).toEqual(['1', '2']);
  });
});
