import { describe, expect, it } from 'vitest';

import {
  buildCondition,
  conditionSummary,
  parseCondition,
  validateConditionDsl,
} from '../condition';

describe('condition DSL', () => {
  it('比较类编解码', () => {
    const parts = parseCondition('gt@@amount|1000');
    expect(parts).toEqual({ type: 'gt', variable: 'amount', value: '1000' });
    expect(buildCondition(parts)).toBe('gt@@amount|1000');
  });

  it('表达式类编解码', () => {
    expect(parseCondition('spel@@#{#days > 2}')).toEqual({
      type: 'spel',
      variable: '',
      value: '#{#days > 2}',
    });
    expect(
      buildCondition({ type: 'spel', variable: '', value: '#{#days > 2}' }),
    ).toBe('spel@@#{#days > 2}');
  });

  it('空串表示其他情况', () => {
    expect(parseCondition('').type).toBe('');
    expect(conditionSummary('')).toBe('其他情况');
    expect(validateConditionDsl('')).toBeNull();
  });

  it('摘要可读', () => {
    expect(conditionSummary('gt@@amount|1000')).toBe('amount > 1000');
    expect(conditionSummary('like@@title|紧急')).toBe('title 包含 紧急');
    expect(conditionSummary('spel@@#{#days > 2}')).toBe('SpEL: #{#days > 2}');
  });

  it('校验比较类必填与括号配对', () => {
    expect(validateConditionDsl('gt@@|1000')).toBe('请填写条件变量');
    expect(validateConditionDsl('gt@@amount|')).toBe('请填写条件值');
    expect(validateConditionDsl('spel@@#{(#days > 2}')).toBe(
      '表达式括号不匹配',
    );
  });

  it('无前缀纯表达式归一化为 spel，避免条件被当成其他情况', () => {
    expect(parseCondition('#leaveDays > 2')).toEqual({
      type: 'spel',
      variable: '',
      value: '#leaveDays > 2',
    });
    expect(conditionSummary('#leaveDays > 2')).toBe('SpEL: #leaveDays > 2');
    expect(validateConditionDsl('#leaveDays > 2')).toBeNull();
    expect(validateConditionDsl('#(leaveDays > 2')).toBe('表达式括号不匹配');
  });

  it('不支持的条件类型给出明确错误', () => {
    expect(validateConditionDsl('in@@status|1')).toBe('不支持的条件类型：in');
  });
});
