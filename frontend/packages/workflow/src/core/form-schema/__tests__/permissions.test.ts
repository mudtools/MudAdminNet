/** 字段权限：应用（hidden/readonly/required）、解析与提交前剥离。 */

import { describe, expect, it } from 'vitest';

import {
  applyFieldPermissions,
  parseFormFieldPermissionMap,
  stripHiddenFields,
} from '../index.js';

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

const subformRule = {
  schemaVersion: 1,
  engine: 'form-create',
  engineVersion: '3.3.6',
  rule: [
    {
      type: 'group',
      field: 'items',
      title: '明细',
      props: {
        rule: [
          {
            type: 'inputNumber',
            field: 'amount',
            title: '金额',
          },
          {
            type: 'subForm',
            field: 'meta',
            title: '分组',
            props: { rule: [{ type: 'input', field: 'note' }] },
          },
        ],
      },
    },
  ],
  option: {},
};

describe('applyFieldPermissions', () => {
  it('hidden 移除、readonly 禁用，原对象不被修改', () => {
    const schema = applyFieldPermissions(validRule as any, {
      reason: 'readonly',
      days: 'hidden',
    });
    expect((schema.rule[0] as any).props.disabled).toBe(true);
    expect((schema.rule[1] as any).display).toBe(false);
    expect((validRule.rule[0] as any).props).toBeUndefined();
  });

  it('required 合并已有必填规则而不重复追加', () => {
    const schema = applyFieldPermissions(validRule as any, {
      reason: 'required',
    });
    expect((schema.rule[0] as any).validate).toEqual([{ required: true }]);
  });

  it('无权限声明时原样返回', () => {
    expect(applyFieldPermissions(validRule as any, undefined)).toBe(validRule);
  });

  it('路径键支持嵌套字段，readonly 落在子规则 props', () => {
    const nested = {
      ...validRule,
      rule: [
        {
          type: 'subForm',
          field: 'items',
          props: { rule: [{ type: 'input', field: 'amount' }] },
        },
      ],
    };
    const applied = applyFieldPermissions(nested as any, {
      'items.amount': 'readonly',
    });
    expect(((applied.rule[0] as any).props as any).rule[0].props.disabled).toBe(
      true,
    );

    const deep = applyFieldPermissions(subformRule as any, {
      'items.amount': 'readonly',
      'items.meta.note': 'hidden',
    });
    const children = ((deep.rule[0] as any).props as any).rule;
    expect(children[0].props.disabled).toBe(true);
    expect(children[1].props.rule[0].display).toBe(false);
    expect((subformRule.rule[0] as any).props.rule[0].props).toBeUndefined();
  });
});

describe('parseFormFieldPermissionMap', () => {
  it('对象与 JSON 字符串都能解析', () => {
    expect(parseFormFieldPermissionMap({ a: 'hidden' })).toEqual({
      a: 'hidden',
    });
    expect(parseFormFieldPermissionMap('{"a":"readonly"}')).toEqual({
      a: 'readonly',
    });
  });

  it('空值 / 非法 JSON / 非对象 / 空对象都返回 undefined', () => {
    expect(parseFormFieldPermissionMap(undefined)).toBeUndefined();
    expect(parseFormFieldPermissionMap(null)).toBeUndefined();
    expect(parseFormFieldPermissionMap('  ')).toBeUndefined();
    expect(parseFormFieldPermissionMap('{oops')).toBeUndefined();
    expect(parseFormFieldPermissionMap('[]')).toBeUndefined();
    expect(parseFormFieldPermissionMap({})).toBeUndefined();
  });

  it('只保留非空字符串权限值', () => {
    expect(
      parseFormFieldPermissionMap({ a: 'hidden', b: '', c: 1 } as never),
    ).toEqual({ a: 'hidden' });
  });
});

describe('stripHiddenFields', () => {
  it('没有权限声明时原样返回', () => {
    const data = { a: 1 };
    expect(stripHiddenFields(data, undefined)).toBe(data);
  });

  it('剥离顶层隐藏字段且不改动入参', () => {
    const data = { reason: '事假', days: 1 };
    expect(stripHiddenFields(data, { days: 'hidden' })).toEqual({
      reason: '事假',
    });
    expect(data).toEqual({ reason: '事假', days: 1 });
  });

  it('剥离嵌套路径与数组内每一行的同名字段', () => {
    const data = {
      items: [
        { amount: 1, note: 'a' },
        { amount: 2, note: 'b' },
      ],
      reason: '事假',
    };
    const stripped = stripHiddenFields(data, { 'items.note': 'hidden' });
    expect(stripped).toEqual({
      items: [{ amount: 1 }, { amount: 2 }],
      reason: '事假',
    });
    expect(data.items[0]).toHaveProperty('note');
  });

  it('非 hidden 权限不剥离字段', () => {
    expect(
      stripHiddenFields({ a: 1, b: 2 }, { a: 'readonly', b: 'required' }),
    ).toEqual({ a: 1, b: 2 });
  });

  it('剥离附件引用数组', () => {
    const data = {
      files: [{ name: 'a.pdf', ossId: '1' }],
      reason: '事假',
    };
    expect(stripHiddenFields(data, { files: 'hidden' })).toEqual({
      reason: '事假',
    });
  });
});
