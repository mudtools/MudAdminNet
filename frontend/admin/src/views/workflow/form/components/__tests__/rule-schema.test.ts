import { describe, expect, it } from 'vitest';

import {
  applyFieldPermissions,
  emptyFormRule,
  extractFormFields,
  parseFormRule,
  stringifyFormRule,
  stripHiddenFields,
  validateFormRule,
} from '../rule-schema';

const validRule = {
  schemaVersion: 1,
  engine: 'form-create',
  engineVersion: '3.3.6',
  rule: [
    {
      type: 'input',
      field: 'reason',
      title: '事由',
      validate: [{ required: true }],
    },
    { type: 'inputNumber', field: 'days', title: '天数' },
  ],
  option: {},
};

describe('rule-schema 契约', () => {
  it('解析空内容返回空包装', () => {
    expect(parseFormRule(null)).toEqual(emptyFormRule());
  });

  it('序列化后可原样解析', () => {
    expect(parseFormRule(stringifyFormRule(validRule as any))).toEqual(
      validRule,
    );
  });

  it('合法包装通过校验并提取字段', () => {
    expect(validateFormRule(validRule as any)).toEqual([]);
    expect(
      extractFormFields(validRule as any).map((item) => item.field),
    ).toEqual(['reason', 'days']);
  });

  it('拒绝脚本/未允许控件/未知键/非法字段名', () => {
    const cases = [
      { ...validRule, rule: [{ type: 'html', field: 'x' }] },
      {
        ...validRule,
        rule: [{ type: 'input', field: 'x', props: { innerHTML: 'x' } }],
      },
      { ...validRule, rule: [{ type: 'input', field: 'x', onClick: 'x' }] },
      { ...validRule, rule: [{ type: 'input', field: 'x', unknownKey: 1 }] },
      { ...validRule, rule: [{ type: 'input', field: '1bad' }] },
      { ...validRule, schemaVersion: 2 },
      { ...validRule, engine: 'other' },
    ];
    for (const item of cases) {
      expect(validateFormRule(item as any).length).toBeGreaterThan(0);
    }
  });

  it('同层字段重复被拒绝', () => {
    const schema = {
      ...validRule,
      rule: [
        { type: 'input', field: 'a' },
        { type: 'input', field: 'a' },
      ],
    };
    expect(validateFormRule(schema as any)).toContain('字段 a 在同一层级重复');
  });

  it('字段权限：hidden 移除、readonly 禁用且提交剥离', () => {
    const schema = applyFieldPermissions(validRule as any, {
      reason: 'readonly',
      days: 'hidden',
    });
    expect(schema.rule[0].props.disabled).toBe(true);
    expect(schema.rule[1].display).toBe(false);
    // 原对象不被修改
    expect((validRule.rule[0] as any).props).toBeUndefined();

    expect(
      stripHiddenFields({ reason: '事假', days: 1 }, { days: 'hidden' }),
    ).toEqual({ reason: '事假' });
  });

  it('子表单字段路径为 parent.child', () => {
    const schema = {
      ...validRule,
      rule: [
        {
          type: 'subForm',
          field: 'items',
          children: [{ type: 'input', field: 'name', title: '名称' }],
        },
      ],
    };
    expect(extractFormFields(schema as any)[1]).toMatchObject({
      field: 'name',
      path: 'items.name',
    });
  });
});
