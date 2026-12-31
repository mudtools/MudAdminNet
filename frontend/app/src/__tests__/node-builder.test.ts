/**
 * 节点树构建单测：布局拍平、容器层级、展示型控件、权限与声明归一。
 */

import type { StartFormSchema } from '@/services/start-form';

import { buildStartFormNodes } from '@/services/start-form';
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

describe('buildStartFormNodes 布局与层级', () => {
  it('布局容器在当前层拍平，路径不包含布局节点', () => {
    const nodes = build([
      {
        type: 'card',
        children: [
          { type: 'input', field: 'a', title: '甲' },
          {
            type: 'fcRow',
            children: [{ type: 'input', field: 'b', title: '乙' }],
          },
        ],
      },
    ]);
    expect(nodes.map((node) => node.field)).toEqual(['a', 'b']);
    expect(nodes.map((node) => node.path)).toEqual(['a', 'b']);
    expect(nodes.every((node) => node.kind === 'field')).toBe(true);
  });

  it('带 children 的 div 也按布局拍平', () => {
    const nodes = build([
      {
        type: 'div',
        children: [{ type: 'input', field: 'inner', title: '内层' }],
      },
    ]);
    expect(nodes).toHaveLength(1);
    expect(nodes[0]?.field).toBe('inner');
  });

  it('subForm 生成 container，子字段路径带父前缀', () => {
    const nodes = build([
      {
        type: 'subForm',
        field: 'applicant',
        title: '申请人',
        props: { rule: [{ type: 'input', field: 'name', title: '姓名' }] },
      },
    ]);
    const container = nodes[0];
    expect(container?.kind).toBe('container');
    expect(container?.field).toBe('applicant');
    expect(container?.path).toBe('applicant');
    expect(container?.children?.[0]?.path).toBe('applicant.name');
  });

  it('group 生成 rows 且 multiple 为 true', () => {
    const nodes = build([
      {
        type: 'group',
        field: 'items',
        title: '明细',
        props: { rule: [{ type: 'inputNumber', field: 'qty', title: '数量' }] },
      },
    ]);
    expect(nodes[0]?.kind).toBe('rows');
    expect(nodes[0]?.multiple).toBe(true);
    expect(nodes[0]?.children?.[0]?.path).toBe('items.qty');
  });

  it('非对象规则项被丢弃，不会中断构建', () => {
    const nodes = build([
      null,
      'x',
      { type: 'input', field: 'ok', title: '有效' },
    ] as unknown[]);
    expect(nodes).toHaveLength(1);
    expect(nodes[0]?.field).toBe('ok');
  });
});

describe('buildStartFormNodes 展示型控件', () => {
  it('aAlert / aDivider / fcTitle 分别归一为 alert / divider / title', () => {
    const nodes = build([
      { type: 'aAlert', props: { title: '注意' } },
      { type: 'aDivider', props: { text: '分割' } },
      { type: 'fcTitle', props: { title: '标题' } },
    ]);
    expect(nodes.map((node) => node.kind)).toEqual([
      'display',
      'display',
      'display',
    ]);
    expect(nodes.map((node) => node.display?.variant)).toEqual([
      'alert',
      'divider',
      'title',
    ]);
    expect(nodes.map((node) => node.display?.text)).toEqual([
      '注意',
      '分割',
      '标题',
    ]);
  });

  it('纯文本 div 归一为 text 展示节点', () => {
    const nodes = build([{ type: 'div', children: ['说明文字'] }]);
    expect(nodes[0]?.kind).toBe('display');
    expect(nodes[0]?.display).toEqual({ text: '说明文字', variant: 'text' });
  });
});

describe('buildStartFormNodes 控件映射与不支持降级', () => {
  it('白名单控件映射到端内可渲染类型', () => {
    const nodes = build([
      { type: 'input', field: 'a', title: '甲' },
      { type: 'input', field: 'b', title: '乙', props: { type: 'textarea' } },
      { type: 'input', field: 'c', title: '丙', props: { type: 'password' } },
      { type: 'inputNumber', field: 'd', title: '丁' },
      { type: 'switch', field: 'e', title: '戊' },
      { type: 'rate', field: 'f', title: '己' },
      { type: 'slider', field: 'g', title: '庚' },
      { type: 'upload', field: 'h', title: '辛' },
      { type: 'billCode', field: 'i', title: '壬' },
    ]);
    expect(nodes.map((node) => node.control)).toEqual([
      'text',
      'textarea',
      'password',
      'number',
      'switch',
      'rate',
      'slider',
      'upload',
      'billCode',
    ]);
  });

  it('字典/远程/办理人选项来源被正确识别', () => {
    const nodes = build([
      {
        type: 'dictSelect',
        field: 'dict',
        title: '字典',
        props: { dictType: 'sys_yes_no' },
      },
      {
        type: 'remoteSelect',
        field: 'remote',
        title: '远程',
        props: { sourceKey: 'erp_goods' },
      },
      { type: 'userSelect', field: 'user', title: '用户' },
      {
        type: 'deptSelect',
        field: 'dept',
        title: '部门',
        props: { multiple: true },
      },
    ]);
    expect(nodes[0]?.optionSource).toEqual({
      dictType: 'sys_yes_no',
      kind: 'dict',
    });
    expect(nodes[1]?.optionSource).toEqual({
      kind: 'remote',
      sourceKey: 'erp_goods',
    });
    expect(nodes[2]?.optionSource).toEqual({
      handlerType: '用户',
      kind: 'handler',
    });
    expect(nodes[3]?.optionSource).toEqual({
      handlerType: '部门',
      kind: 'handler',
    });
    expect(nodes[3]?.control).toBe('multi');
  });

  it('不支持的控件降级为 unsupported 并带中文原因', () => {
    const nodes = build([
      { type: 'tree', field: 'tree', title: '树' },
      { type: 'signaturePad', field: 'sign', title: '签名' },
      { type: 'fcEditor', field: 'rich', title: '富文本' },
    ]);
    expect(nodes.every((node) => node.control === 'unsupported')).toBe(true);
    expect(nodes.map((node) => node.unsupportedReason)).toEqual([
      '树形控件',
      '手写签名',
      '富文本',
    ]);
  });

  it('静态选项保留 label/value/disabled，非法项被丢弃', () => {
    const nodes = build([
      {
        type: 'select',
        field: 's',
        title: '下拉',
        options: [
          { label: '是', value: 'Y' },
          { label: '', value: 'N', disabled: true },
          { label: '坏', value: { deep: 1 } },
          'not-an-object',
        ],
      },
    ]);
    expect(nodes[0]?.options).toEqual([
      { label: '是', value: 'Y' },
      { label: 'N', value: 'N', disabled: true },
    ]);
    expect(nodes[0]?.optionSource).toEqual({ kind: 'static' });
  });
});

describe('buildStartFormNodes 字段权限与校验声明', () => {
  it('hidden / readonly / required 按路径生效', () => {
    const nodes = build(
      [
        { type: 'input', field: 'a', title: '甲' },
        { type: 'input', field: 'b', title: '乙' },
        { type: 'input', field: 'c', title: '丙' },
        {
          type: 'subForm',
          field: 'sub',
          title: '子表',
          props: { rule: [{ type: 'input', field: 'name', title: '姓名' }] },
        },
      ],
      { a: 'hidden', b: 'readonly', c: 'required', 'sub.name': 'hidden' },
    );
    expect(nodes[0]?.hidden).toBe(true);
    expect(nodes[1]?.disabled).toBe(true);
    expect(nodes[2]?.required).toBe(true);
    expect(nodes[3]?.children?.[0]?.hidden).toBe(true);
  });

  it('display:false 与 hidden:true 也算隐藏', () => {
    const nodes = build([
      { type: 'input', field: 'a', title: '甲', display: false },
      { type: 'input', field: 'b', title: '乙', hidden: true },
    ]);
    expect(nodes.map((node) => node.hidden)).toEqual([true, true]);
  });

  it('validate 归一：notRequired 忽略，无效规则丢弃', () => {
    const nodes = build([
      {
        type: 'input',
        field: 'a',
        title: '甲',
        validate: [
          { required: true, message: '必填甲' },
          { mode: 'notRequired' },
          { pattern: '^\\d+$', min: 1, max: 5 },
          { mode: 'required' },
        ],
      },
    ]);
    expect(nodes[0]?.validate).toEqual([
      { required: true, message: '必填甲' },
      { required: false, pattern: '^\\d+$', min: 1, max: 5 },
      { required: true },
    ]);
    expect(nodes[0]?.required).toBe(true);
  });

  it('control 联动声明只保留合法条件、方法与目标字段', () => {
    const nodes = build([
      {
        type: 'input',
        field: 'a',
        title: '甲',
        control: [
          { condition: '==', method: 'display', rule: ['b'], value: '1' },
          { condition: '???', method: 'display', rule: ['b'] },
          { condition: '==', method: 'explode', rule: ['b'] },
          { condition: '==', method: 'display', rule: ['1bad'] },
          { condition: '==', method: 'display', rule: [] },
        ],
      },
    ]);
    expect(nodes[0]?.controlRules).toEqual([
      { condition: '==', method: 'display', targets: ['b'], value: '1' },
    ]);
  });

  it('缺省标题回退到字段名，缺省占位符按标题生成', () => {
    const nodes = build([{ type: 'input', field: 'a' }]);
    expect(nodes[0]?.title).toBe('a');
    expect(nodes[0]?.placeholder).toBe('请填写a');
  });

  it('保留 rule.value 作为默认值', () => {
    const nodes = build([
      { type: 'input', field: 'a', title: '甲', value: '预设' },
    ]);
    expect(nodes[0]?.defaultValue).toBe('预设');
  });
});
