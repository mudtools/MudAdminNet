/**
 * 表单数据单测：初始值、零值、路径读取与公式重算。
 */

import type { StartFormSchema } from '@/services/start-form';

import {
  applyStartFormFormulas,
  buildStartFormNodes,
  createStartFormData,
  createStartFormRow,
  readPath,
} from '@/services/start-form';
import { describe, expect, it } from 'vitest';

function schema(rule: unknown[]): StartFormSchema {
  return {
    schemaVersion: 1,
    engine: 'form-create',
    engineVersion: '3.3.6',
    rule: rule as StartFormSchema['rule'],
    option: {},
  };
}

function build(rule: unknown[]) {
  return buildStartFormNodes(schema(rule));
}

describe('readPath', () => {
  it('读取点分路径，数字段按数组下标处理', () => {
    const data = { a: { b: 1 }, items: [{ name: 'x' }] };
    expect(readPath(data, 'a.b')).toBe(1);
    expect(readPath(data, 'items.0.name')).toBe('x');
    expect(readPath(data, 'a.missing.deep')).toBeUndefined();
    expect(readPath(data, '')).toBe(data);
  });
});

describe('createStartFormData / createStartFormRow', () => {
  it('按控件类型给零值，默认值优先', () => {
    const nodes = build([
      { type: 'input', field: 'text', title: '文本' },
      { type: 'inputNumber', field: 'num', title: '数字' },
      { type: 'switch', field: 'flag', title: '开关' },
      { type: 'checkbox', field: 'multi', title: '多选' },
      { type: 'input', field: 'preset', title: '预设', value: 'v' },
      {
        type: 'group',
        field: 'rows',
        title: '明细',
        props: { rule: [{ type: 'input', field: 'q', title: '量' }] },
      },
      {
        type: 'subForm',
        field: 'sub',
        title: '子表',
        props: { rule: [{ type: 'input', field: 'n', title: '名' }] },
      },
      { type: 'aAlert', props: { title: '提示' } },
    ]);
    expect(createStartFormData(nodes)).toEqual({
      text: '',
      num: null,
      flag: false,
      multi: [],
      preset: 'v',
      rows: [],
      sub: { n: '' },
    });
  });

  it('新增一行按子规则生成初始值', () => {
    const nodes = build([
      {
        type: 'group',
        field: 'rows',
        title: '明细',
        props: {
          rule: [
            { type: 'input', field: 'q', title: '量' },
            { type: 'inputNumber', field: 'n', title: '数' },
          ],
        },
      },
    ]);
    const [group] = nodes;
    if (!group) throw new Error('未生成明细行节点');
    expect(createStartFormRow(group)).toEqual({ q: '', n: null });
  });
});

describe('applyStartFormFormulas', () => {
  it('无公式时不做任何改动', () => {
    expect(applyStartFormFormulas([], { a: 1 })).toEqual({
      changed: false,
      values: {},
    });
  });

  it('按公式重算并只返回发生变化的字段', () => {
    const rule = [
      { type: 'inputNumber', field: 'price', title: '单价' },
      { type: 'inputNumber', field: 'qty', title: '数量' },
      {
        type: 'inputNumber',
        field: 'total',
        title: '合计',
        calculate: { expr: '#{price * qty}' },
      },
    ];
    const result = applyStartFormFormulas(rule, {
      price: 12,
      qty: 3,
      total: null,
    });
    expect(result.changed).toBe(true);
    expect(result.values).toEqual({ total: 36 });
  });

  it('引用为空时把目标字段置空', () => {
    const rule = [
      { type: 'inputNumber', field: 'a', title: '甲' },
      {
        type: 'inputNumber',
        field: 'b',
        title: '乙',
        calculate: { expr: '#{a * 2}' },
      },
    ];
    const result = applyStartFormFormulas(rule, { a: '', b: 5 });
    expect(result.changed).toBe(true);
    expect(result.values).toEqual({ b: null });
  });

  it('隐藏字段的公式不参与重算', () => {
    const rule = [
      { type: 'inputNumber', field: 'a', title: '甲' },
      {
        type: 'inputNumber',
        field: 'b',
        title: '乙',
        hidden: true,
        calculate: { expr: '#{a * 2}' },
      },
    ];
    expect(applyStartFormFormulas(rule, { a: 2, b: null })).toEqual({
      changed: false,
      values: {},
    });
  });
});
