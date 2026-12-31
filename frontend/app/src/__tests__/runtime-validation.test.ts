/**
 * 运行期值校验单测：必填、格式、区间、隐藏跳过与不支持字段收集。
 */

import type { StartFormSchema } from '@/services/start-form';

import {
  buildStartFormNodes,
  collectUnsupportedFields,
  validateStartForm,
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

function build(rule: unknown[], permissions?: Record<string, string>) {
  return buildStartFormNodes(schema(rule), permissions);
}

describe('validateStartForm', () => {
  it('必填缺失时按完整路径给中文错误', () => {
    const nodes = build([
      {
        type: 'input',
        field: 'name',
        title: '姓名',
        validate: [{ required: true, message: '请填写姓名' }],
      },
    ]);
    expect(validateStartForm(nodes, { name: '' })).toEqual({
      name: '请填写姓名',
    });
    expect(validateStartForm(nodes, { name: '张三' })).toEqual({});
  });

  it('没有自定义文案时回退到「请填写{标题}」', () => {
    const nodes = build([
      {
        type: 'input',
        field: 'name',
        title: '姓名',
        validate: [{ required: true }],
      },
    ]);
    expect(validateStartForm(nodes, { name: '  ' })).toEqual({
      name: '请填写姓名',
    });
  });

  it('字段权限隐藏与联动隐藏都不参与校验', () => {
    const nodes = build(
      [
        {
          type: 'input',
          field: 'secret',
          title: '机密',
          validate: [{ required: true }],
        },
        {
          type: 'select',
          field: 'type',
          title: '类型',
          control: [
            {
              condition: '==',
              method: 'display',
              rule: ['detail'],
              value: 'a',
            },
          ],
        },
        {
          type: 'input',
          field: 'detail',
          title: '明细',
          validate: [{ required: true }],
        },
      ],
      { secret: 'hidden' },
    );
    expect(validateStartForm(nodes, { type: 'b', detail: '' })).toEqual({});
  });

  it('不支持控件不参与校验（由 collectUnsupportedRequiredFields 单独拦）', () => {
    const nodes = build([
      { type: 'tree', field: 't', title: '树', validate: [{ required: true }] },
    ]);
    expect(validateStartForm(nodes, { t: '' })).toEqual({});
  });

  it('子表单与明细行的错误路径带父级与下标', () => {
    const nodes = build([
      {
        type: 'subForm',
        field: 'sub',
        title: '子表',
        props: {
          rule: [
            {
              type: 'input',
              field: 'n',
              title: '名',
              validate: [{ required: true }],
            },
          ],
        },
      },
      {
        type: 'group',
        field: 'rows',
        title: '明细',
        props: {
          rule: [
            {
              type: 'input',
              field: 'q',
              title: '量',
              validate: [{ required: true }],
            },
          ],
        },
      },
    ]);
    const errors = validateStartForm(nodes, {
      sub: { n: '' },
      rows: [{ q: '有' }, { q: '' }],
    });
    expect(errors).toEqual({
      'sub.n': '请填写名',
      'rows.1.q': '请填写量',
    });
  });

  it('联动隐藏的容器（子表/分组）内部必填不参与校验', () => {
    const nodes = build([
      {
        type: 'select',
        field: 'type',
        title: '类型',
        control: [
          {
            condition: '==',
            method: 'display',
            rule: ['sub', 'rows'],
            value: 'a',
          },
        ],
      },
      {
        type: 'subForm',
        field: 'sub',
        title: '子表',
        props: {
          rule: [
            {
              type: 'input',
              field: 'n',
              title: '名',
              validate: [{ required: true }],
            },
          ],
        },
      },
      {
        type: 'group',
        field: 'rows',
        title: '明细',
        props: {
          rule: [
            {
              type: 'input',
              field: 'q',
              title: '量',
              validate: [{ required: true }],
            },
          ],
        },
      },
    ]);
    expect(
      validateStartForm(nodes, {
        rows: [{ q: '' }],
        sub: { n: '' },
        type: 'b',
      }),
    ).toEqual({});
    expect(
      validateStartForm(nodes, {
        rows: [{ q: '' }],
        sub: { n: '' },
        type: 'a',
      }),
    ).toEqual({ 'rows.0.q': '请填写量', 'sub.n': '请填写名' });
  });

  it('pattern / min / max 规则生效', () => {
    const nodes = build([
      {
        type: 'input',
        field: 'code',
        title: '编码',
        validate: [{ pattern: '^[A-Z]{2}$', message: '编码格式不正确' }],
      },
      {
        type: 'inputNumber',
        field: 'qty',
        title: '数量',
        validate: [{ min: 1, max: 3 }],
      },
    ]);
    expect(validateStartForm(nodes, { code: 'ab', qty: 5 })).toEqual({
      code: '编码格式不正确',
      qty: '不能大于 3',
    });
    expect(validateStartForm(nodes, { code: 'AB', qty: 2 })).toEqual({});
  });
});

describe('collectUnsupportedFields', () => {
  it('收集可见的不支持字段，隐藏字段与容器递归', () => {
    const nodes = build(
      [
        { type: 'tree', field: 'visible', title: '可见树' },
        { type: 'tree', field: 'hiddenTree', title: '隐藏树' },
        {
          type: 'subForm',
          field: 'sub',
          title: '子表',
          props: {
            rule: [{ type: 'signaturePad', field: 'sign', title: '签名' }],
          },
        },
      ],
      { hiddenTree: 'hidden' },
    );
    expect(collectUnsupportedFields(nodes)).toEqual([
      '可见树（树形控件）',
      '签名（手写签名）',
    ]);
  });

  it('字段权限隐藏的容器内不支持字段不再收集', () => {
    const nodes = build(
      [
        {
          type: 'subForm',
          field: 'sub',
          title: '子表',
          props: {
            rule: [{ type: 'tree', field: 't', title: '隐藏容器树' }],
          },
        },
      ],
      { sub: 'hidden' },
    );
    expect(collectUnsupportedFields(nodes)).toEqual([]);
  });
});
