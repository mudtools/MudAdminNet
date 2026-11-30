import type { ConditionAst, ConditionCompareAst } from '../condition-ast.js';

import { describe, expect, it } from 'vitest';

import {
  CONDITION_AST_MAX_LENGTH,
  CONDITION_AST_PREFIX,
  decodeConditionAst,
  serializeConditionAst,
  validateConditionAst,
  walkConditionAst,
} from '../condition-ast.js';

function compare(value: unknown = 1): ConditionCompareAst {
  return {
    field: 'formData.amount',
    op: 'compare',
    operator: 'gt',
    value: value as ConditionCompareAst['value'],
  };
}

describe('condition-v1 AST', () => {
  it('比较值保留数字、布尔与标量数组类型', () => {
    for (const value of [1000, true, '紧急', ['a', 'b']]) {
      const ast: ConditionAst = {
        ...compare(),
        operator: Array.isArray(value) ? 'in' : 'eq',
        value,
      } as ConditionAst;
      const raw = serializeConditionAst(ast);
      expect(decodeConditionAst(raw)).toEqual({ ast, error: null });
    }
    const between = serializeConditionAst({
      ...compare(),
      operator: 'between',
      value: [1, 2],
    });
    expect(decodeConditionAst(between).ast).toMatchObject({ value: [1, 2] });
  });

  it('支持 all/any、摘要与先序遍历', () => {
    const ast: ConditionAst = {
      children: [
        compare(1000),
        { ...compare(), field: 'formData.urgent', operator: 'eq', value: true },
      ],
      op: 'all',
    };
    const raw = serializeConditionAst(ast);
    expect(raw.startsWith(CONDITION_AST_PREFIX)).toBe(true);
    expect(decodeConditionAst(raw).ast).toEqual(ast);
    const fields: string[] = [];
    const decoded = decodeConditionAst(raw);
    if (decoded.ast)
      walkConditionAst(decoded.ast, (node) => fields.push(node.field));
    expect(fields).toEqual(['formData.amount', 'formData.urgent']);
    expect(validateConditionAst(ast)).toBeNull();
  });

  it('非法 envelope 不降级为表达式', () => {
    expect(decodeConditionAst('condition-v1@@')).toMatchObject({
      ast: null,
      error: expect.any(String),
    });
    expect(decodeConditionAst('condition-v1@@not-json').error).toContain(
      'JSON',
    );
    expect(decodeConditionAst('gt@@amount|1')).toEqual({
      ast: null,
      error: null,
    });
  });

  it.each([
    [{ ...compare(), field: 'formData.__proto__.x' }, '路径'],
    [{ ...compare(), field: 'formData' }, '路径'],
    [{ ...compare(), operator: 'in', value: 'a' }, '集合'],
    [{ ...compare(), operator: 'in', value: [] }, '集合'],
    [{ ...compare(), operator: 'in', value: [null] }, '集合'],
    [{ ...compare(), operator: 'between', value: [1] }, '区间'],
    [{ ...compare(), value: null }, '标量'],
    [{ ...compare(), value: { amount: 1 } }, '标量'],
    [{ ...compare(), extra: true }, '属性'],
    [{ children: [], op: 'all' }, '至少'],
    [{ children: [compare()], op: 'all', extra: true }, '属性'],
  ])('拒绝非法比较或条件组 %#', (ast, message) => {
    expect(validateConditionAst(ast)).toContain(message);
  });

  it('限制深度、总节点数、组子项与序列化体积', () => {
    let deep: ConditionAst = compare();
    for (let index = 0; index < 5; index += 1) {
      deep = { children: [deep], op: 'all' };
    }
    expect(validateConditionAst(deep)).toContain('嵌套');

    const wide: ConditionAst = {
      children: Array.from({ length: 21 }, () => compare()),
      op: 'any',
    };
    expect(validateConditionAst(wide)).toContain('子项');

    const many: ConditionAst = {
      children: Array.from({ length: 20 }, () => ({
        children: Array.from({ length: 5 }, () => compare()),
        op: 'all' as const,
      })),
      op: 'all',
    };
    expect(validateConditionAst(many)).toContain('节点');

    const hugeAst = {
      ...compare('x'.repeat(CONDITION_AST_MAX_LENGTH)),
      operator: 'eq' as const,
    };
    const huge = `${CONDITION_AST_PREFIX}${JSON.stringify(hugeAst)}`;
    expect(decodeConditionAst(huge).error).toContain('字符');
    expect(() => serializeConditionAst(hugeAst)).toThrow('字符');
  });

  it('拒绝循环引用', () => {
    const group: { children: ConditionAst[]; op: 'all' } = {
      children: [],
      op: 'all',
    };
    group.children.push(group);
    expect(validateConditionAst(group)).toContain('循环');
  });
});
