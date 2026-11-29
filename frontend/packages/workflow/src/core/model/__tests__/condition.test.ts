import { describe, expect, it } from 'vitest';

import {
  buildCondition,
  conditionSummary,
  parseCondition,
  validateConditionDsl,
} from '../condition.js';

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

  it('比较类按后端口径校验分隔符并允许空比较值', () => {
    expect(validateConditionDsl('gt@@amount')).toBe(
      '条件表达式格式应为[变量|值]',
    );
    expect(validateConditionDsl('gt@@|1000')).toBeNull();
    expect(validateConditionDsl('gt@@amount|')).toBeNull();
    expect(validateConditionDsl('spel@@#{(#days > 2}')).toContain('括号不匹配');
  });

  it('类型大小写、首个分隔符与比较值中的竖线按后端语义解析', () => {
    expect(parseCondition(' EQ @@ status|A@@B|C ')).toEqual({
      type: 'eq',
      variable: 'status',
      value: 'A@@B|C',
    });
    expect(parseCondition('NOTLIKE@@title|a|b').type).toBe('notLike');
    expect(validateConditionDsl('SPEL@@amount > 1')).toBeNull();
  });

  it('无前缀纯表达式归一化为 spel，避免条件被当成其他情况', () => {
    expect(parseCondition('#leaveDays > 2')).toEqual({
      type: 'spel',
      variable: '',
      value: '#leaveDays > 2',
    });
    expect(conditionSummary('#leaveDays > 2')).toBe('SpEL: #leaveDays > 2');
    expect(validateConditionDsl('#leaveDays > 2')).toBeNull();
    expect(validateConditionDsl('#(leaveDays > 2')).not.toBeNull();
  });

  it('表达式使用安全公式解析器识别真实语法错误', () => {
    expect(validateConditionDsl('spel@@amount *')).toContain('无法解析');
    expect(validateConditionDsl('a &&')).toContain('无法解析');
    expect(validateConditionDsl('spel@@#{(#days > 2}')).toContain('括号不匹配');
    expect(validateConditionDsl('spel@@#{amount *}')).toContain('无法解析');
    expect(validateConditionDsl('spel@@#{amount * 2 > 10}')).toBeNull();
  });

  it('工作流表达式允许合法 Bean 调用并拒绝非法格式', () => {
    expect(validateConditionDsl('@accessPolicy.canAccess(#days)')).toBeNull();
    expect(validateConditionDsl('@accessPolicy(#days)')).toContain(
      'Bean 调用格式非法',
    );
    expect(validateConditionDsl("@accessPolicy.eval('a@b')")).toBeNull();
  });

  it('不支持的条件类型给出明确错误', () => {
    expect(validateConditionDsl('in@@status|1')).toBe('不支持的条件类型：in');
  });
});

describe('condition-v1 与条件模型', () => {
  it('AST 编解码保持类型化比较值与 formData 路径', () => {
    const raw =
      'condition-v1@@{"op":"compare","field":"formData.amount","operator":"gt","value":1000}';
    const parts = parseCondition(raw);
    expect(parts.type).toBe('condition-v1');
    expect(parts.variable).toBe('formData.amount');
    expect(parts.ast).toEqual({
      field: 'formData.amount',
      op: 'compare',
      operator: 'gt',
      value: 1000,
    });
    expect(buildCondition(parts)).toBe(raw);
    expect(conditionSummary(raw)).toBe('formData.amount > 1000');
    expect(validateConditionDsl(raw)).toBeNull();
  });

  it('条件组可往返并生成递归摘要', () => {
    const raw =
      'condition-v1@@{"op":"all","children":[{"op":"compare","field":"formData.urgent","operator":"eq","value":true},{"op":"compare","field":"formData.leaveType","operator":"in","value":["annual","sick"]}]}';
    expect(buildCondition(parseCondition(raw))).toBe(raw);
    expect(conditionSummary(raw)).toContain('且');
    expect(conditionSummary(raw)).toContain('formData.urgent = true');
  });

  it('非法 AST 保留错误类型，不降级成 SpEL', () => {
    const raw =
      'condition-v1@@{"op":"compare","field":"formData","operator":"eq","value":1}';
    const parsed = parseCondition(raw);
    expect(parsed).toMatchObject({ type: 'condition-v1' });
    expect(parsed).not.toHaveProperty('ast');
    expect(conditionSummary(raw)).toBe('条件格式错误');
    expect(validateConditionDsl(raw)).toContain('路径');
    expect(buildCondition(parsed)).toBe(raw);
  });
});
