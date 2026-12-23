/** 提交前数据整备：联动隐藏（含容器/行作用域）、权限隐藏与公式顺序。 */

import { describe, expect, it } from 'vitest';

import { evaluateLinkage, stripSubmitFormData } from '../index.js';

describe('evaluateLinkage 兼容两种规则形态', () => {
  it('controlRules 与原始 rule.control 求值等价', () => {
    const nodes = (): any[] => [
      {
        field: 'type',
        controlRules: [
          {
            condition: '==',
            method: 'display',
            targets: ['detail'],
            value: 'a',
          },
        ],
      },
      {
        field: 'type',
        control: [
          {
            condition: '==',
            method: 'display',
            rule: ['detail'],
            value: 'a',
          },
        ],
      },
    ];
    const controlRulesNode = nodes()[0];
    const rawControlNode = nodes()[1];
    for (const data of [{ type: 'a' }, { type: 'b' }]) {
      const expected = evaluateLinkage([controlRulesNode], data);
      expect(evaluateLinkage([rawControlNode], data)).toEqual(expected);
      expect(Object.keys(expected)).toEqual(['detail']);
    }
    expect(
      evaluateLinkage([rawControlNode], { type: 'a' }).detail?.hidden,
    ).toBe(false);
    expect(
      evaluateLinkage([rawControlNode], { type: 'b' }).detail?.hidden,
    ).toBe(true);
  });

  it('原始 control 缺省 method 按显隐处理，非法条件与目标被忽略', () => {
    const state = evaluateLinkage(
      [
        {
          field: 'type',
          control: [
            { condition: '==', rule: ['detail'], value: 'a' },
            { condition: 'unknown', method: 'display', rule: ['x'], value: 1 },
            {
              condition: '==',
              method: 'display',
              rule: ['bad target'],
              value: 1,
            },
          ],
        },
        {
          field: 'level',
          control: [
            {
              condition: '>=',
              method: 'required',
              rule: ['detail'],
              value: 3,
            },
          ],
        },
      ],
      { level: 5, type: 'b' },
    );
    expect(state).toEqual({ detail: { hidden: true, required: true } });
  });
});

describe('stripSubmitFormData', () => {
  it('剥离根层联动隐藏字段，保留可见字段且不改动入参', () => {
    const data = { detail: '不应提交', type: 'b' };
    const rule = [
      {
        type: 'select',
        field: 'type',
        control: [
          {
            condition: '==',
            method: 'display',
            rule: ['detail'],
            value: 'a',
          },
        ],
      },
      { type: 'input', field: 'detail' },
    ];
    const result = stripSubmitFormData(data, { rule });
    expect(result).toEqual({ type: 'b' });
    expect(data).toEqual({ detail: '不应提交', type: 'b' });
  });

  it('布局容器 children 视为同层作用域', () => {
    const rule = [
      {
        type: 'fcRow',
        children: [
          {
            type: 'select',
            field: 'type',
            control: [
              {
                condition: '==',
                method: 'display',
                rule: ['detail'],
                value: 'a',
              },
            ],
          },
          { type: 'input', field: 'detail' },
        ],
      },
    ];
    expect(
      stripSubmitFormData({ detail: '隐藏', type: 'b' }, { rule }),
    ).toEqual({ type: 'b' });
    expect(
      stripSubmitFormData({ detail: '显示', type: 'a' }, { rule }),
    ).toEqual({ detail: '显示', type: 'a' });
  });

  it('子表与明细行按独立作用域逐行剥离', () => {
    const rule = [
      {
        type: 'subForm',
        field: 'sub',
        props: {
          rule: [
            {
              type: 'select',
              field: 'kind',
              control: [
                {
                  condition: '==',
                  method: 'display',
                  rule: ['extra'],
                  value: 'show',
                },
              ],
            },
            { type: 'input', field: 'extra' },
          ],
        },
      },
      {
        type: 'group',
        field: 'rows',
        props: {
          rule: [
            {
              type: 'select',
              field: 'kind',
              control: [
                {
                  condition: '==',
                  method: 'display',
                  rule: ['extra'],
                  value: 'show',
                },
              ],
            },
            { type: 'input', field: 'extra' },
          ],
        },
      },
    ];
    const result = stripSubmitFormData(
      {
        rows: [
          { extra: '行一可见', kind: 'show' },
          { extra: '行二隐藏', kind: 'hide' },
        ],
        sub: { extra: '子表单隐藏', kind: 'hide' },
      },
      { rule },
    );
    expect(result).toEqual({
      rows: [{ extra: '行一可见', kind: 'show' }, { kind: 'hide' }],
      sub: { kind: 'hide' },
    });
  });

  it('字段权限隐藏先于联动剥离，且公式不会复活被隐藏字段', () => {
    const rule = [
      { type: 'inputNumber', field: 'price' },
      { type: 'inputNumber', field: 'qty' },
      {
        type: 'inputNumber',
        field: 'total',
        calculate: { expr: '#{price * qty}' },
      },
      {
        type: 'select',
        field: 'type',
        control: [
          {
            condition: '==',
            method: 'display',
            rule: ['remark'],
            value: 'a',
          },
        ],
      },
      { type: 'input', field: 'remark' },
    ];
    const result = stripSubmitFormData(
      { price: 10, qty: 4, remark: '联动隐藏', total: null, type: 'b' },
      {
        permissions: { qty: 'hidden', total: 'hidden' },
        rule,
      },
    );
    // qty 权限隐藏后公式引用缺失，total 置空但仍被二次权限剥离
    expect(result).toEqual({ price: 10, type: 'b' });
  });

  it('公式回填不再复活被联动隐藏的字段', () => {
    const rule = [
      { type: 'inputNumber', field: 'price' },
      { type: 'inputNumber', field: 'qty' },
      {
        type: 'inputNumber',
        field: 'total',
        calculate: { expr: '#{price * qty}' },
      },
      {
        type: 'select',
        field: 'type',
        control: [
          {
            condition: '==',
            method: 'display',
            rule: ['total'],
            value: 'show',
          },
        ],
      },
    ];
    // 公式只认静态显隐，会给联动隐藏的 total 算出 40；回填后必须再剥一次。
    expect(
      stripSubmitFormData({ price: 10, qty: 4, type: 'hide' }, { rule }),
    ).toEqual({ price: 10, qty: 4, type: 'hide' });
  });

  it('无规则时只按权限剥离；无选项时返回深拷贝', () => {
    const data = { a: 1, secret: 'x' };
    expect(
      stripSubmitFormData(data, { permissions: { secret: 'hidden' } }),
    ).toEqual({ a: 1 });
    const copy = stripSubmitFormData(data);
    expect(copy).toEqual(data);
    expect(copy).not.toBe(data);
    expect(stripSubmitFormData(undefined as never)).toEqual({});
  });
});
