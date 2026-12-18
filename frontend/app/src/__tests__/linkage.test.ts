/**
 * 联动求值单测：条件匹配、显隐/必填/禁用联动语义。
 */

import { evaluateLinkage, matchCondition } from '@/services/start-form';
import { describe, expect, it } from 'vitest';

describe('matchCondition', () => {
  it('空值条件按去空格后的空判断', () => {
    expect(matchCondition('empty', '', '')).toBe(true);
    expect(matchCondition('empty', '  ', '')).toBe(true);
    expect(matchCondition('notEmpty', 'x', '')).toBe(true);
    expect(matchCondition('empty', ['a'], '')).toBe(false);
  });

  it('in / notIn 支持数组与单值', () => {
    expect(matchCondition('in', 'a', ['a', 'b'])).toBe(true);
    expect(matchCondition('notIn', 'c', ['a', 'b'])).toBe(true);
    expect(matchCondition('in', 'a', 'a')).toBe(true);
  });

  it('相等比较按字符串归一', () => {
    expect(matchCondition('==', 1, '1')).toBe(true);
    expect(matchCondition('!=', 2, '1')).toBe(true);
  });

  it('数值比较在不可解析时返回 false', () => {
    expect(matchCondition('>', 5, 3)).toBe(true);
    expect(matchCondition('<=', 3, 3)).toBe(true);
    expect(matchCondition('>=', 2, 3)).toBe(false);
    expect(matchCondition('>', 'abc', 3)).toBe(false);
  });
});

describe('evaluateLinkage', () => {
  function linkageNodes() {
    return [
      {
        type: 'select',
        field: 'type',
        title: '类型',
        controlRules: [
          {
            condition: '==',
            method: 'display' as const,
            targets: ['detail'],
            value: 'a',
          },
          {
            condition: 'notEmpty',
            method: 'required' as const,
            targets: ['reason'],
          },
          {
            condition: 'in',
            method: 'disabled' as const,
            targets: ['amount'],
            value: ['a', 'b'],
          },
        ],
      },
      { type: 'input', field: 'detail', title: '明细', controlRules: [] },
      { type: 'input', field: 'reason', title: '事由', controlRules: [] },
      {
        type: 'inputNumber',
        field: 'amount',
        title: '金额',
        controlRules: [],
      },
    ] as never;
  }

  it('条件不满足时 display 联动隐藏目标字段', () => {
    expect(evaluateLinkage(linkageNodes(), { type: 'b' }).detail?.hidden).toBe(
      true,
    );
    expect(evaluateLinkage(linkageNodes(), { type: 'a' }).detail?.hidden).toBe(
      false,
    );
  });

  it('required / disabled 联动分别生效', () => {
    expect(
      evaluateLinkage(linkageNodes(), { type: 'a' }).reason?.required,
    ).toBe(true);
    expect(
      evaluateLinkage(linkageNodes(), { type: 'a' }).amount?.disabled,
    ).toBe(true);
    expect(
      evaluateLinkage(linkageNodes(), { type: 'c' }).amount?.disabled,
    ).toBe(false);
  });

  it('缺少作用域数据时按空对象处理，不抛错', () => {
    expect(evaluateLinkage(linkageNodes(), undefined).detail?.hidden).toBe(
      true,
    );
  });
});
