/**
 * 移动端在线表单引擎（`@/services/start-form-schema`）单测。
 *
 * 覆盖：包装 JSON 解析的各类非法输入、节点构建的边界（布局拍平 / 容器层级 /
 * 展示型控件 / 不支持控件 / 字段权限 / 联动声明）、初始数据、联动求值、整表校验、
 * 不支持字段收集、隐藏字段剥离与公式重算。
 */

import {
  applyStartFormFormulas,
  buildStartFormNodes,
  collectUnsupportedFields,
  createStartFormData,
  createStartFormRow,
  evaluateLinkage,
  parseFieldPermissions,
  parseStartFormRule,
  readPath,
  stripHiddenFields,
  validateStartForm,
} from '@/services/start-form-schema';
import { describe, expect, it } from 'vitest';

/** 包装成后端存储的表单内容 JSON。 */
function content(rule: unknown[], option: Record<string, unknown> = {}) {
  return JSON.stringify({
    schemaVersion: 1,
    engine: 'form-create',
    engineVersion: '1.2.3',
    rule,
    option,
  });
}

function build(rule: unknown[], permissions?: Record<string, string>) {
  return buildStartFormNodes(parseStartFormRule(content(rule)), permissions);
}

describe('parseStartFormRule', () => {
  it('空内容与空白内容给出中文提示', () => {
    expect(() => parseStartFormRule(undefined)).toThrow(
      '该流程尚未配置可填写的表单内容。',
    );
    expect(() => parseStartFormRule(null)).toThrow(
      '该流程尚未配置可填写的表单内容。',
    );
    expect(() => parseStartFormRule('   ')).toThrow(
      '该流程尚未配置可填写的表单内容。',
    );
  });

  it('非法 JSON / 非对象 / 缺 rule 都拒绝', () => {
    expect(() => parseStartFormRule('{oops')).toThrow(
      '表单内容不是合法 JSON。',
    );
    expect(() => parseStartFormRule('[]')).toThrow(
      '表单内容必须是 JSON 对象。',
    );
    expect(() =>
      parseStartFormRule(
        JSON.stringify({ schemaVersion: 1, engine: 'form-create' }),
      ),
    ).toThrow('表单内容缺少 rule 数组。');
  });

  it('schemaVersion 与 engine 必须严格匹配', () => {
    expect(() =>
      parseStartFormRule(
        JSON.stringify({ schemaVersion: 2, engine: 'form-create', rule: [] }),
      ),
    ).toThrow('表单内容 schemaVersion 必须为 1。');
    expect(() =>
      parseStartFormRule(
        JSON.stringify({ schemaVersion: 1, engine: 'other', rule: [] }),
      ),
    ).toThrow('表单内容 engine 必须为 form-create。');
  });

  it('engineVersion / option 类型非法时拒绝', () => {
    expect(() =>
      parseStartFormRule(
        JSON.stringify({
          schemaVersion: 1,
          engine: 'form-create',
          engineVersion: 1,
          rule: [],
        }),
      ),
    ).toThrow('表单内容 engineVersion 必须是字符串。');
    expect(() =>
      parseStartFormRule(
        JSON.stringify({
          schemaVersion: 1,
          engine: 'form-create',
          option: [],
          rule: [],
        }),
      ),
    ).toThrow('表单内容 option 必须是对象。');
  });

  it('缺省 engineVersion / option 时补空值', () => {
    const schema = parseStartFormRule(
      JSON.stringify({ schemaVersion: 1, engine: 'form-create', rule: [] }),
    );
    expect(schema).toEqual({
      engine: 'form-create',
      engineVersion: '',
      option: {},
      rule: [],
      schemaVersion: 1,
    });
  });
});

describe('parseFieldPermissions', () => {
  it('对象与 JSON 字符串都能解析', () => {
    expect(parseFieldPermissions({ a: 'hidden' })).toEqual({ a: 'hidden' });
    expect(parseFieldPermissions('{"a":"readonly"}')).toEqual({
      a: 'readonly',
    });
  });

  it('空值 / 非法 JSON / 非对象 / 空对象都返回 undefined', () => {
    expect(parseFieldPermissions(undefined)).toBeUndefined();
    expect(parseFieldPermissions(null)).toBeUndefined();
    expect(parseFieldPermissions('  ')).toBeUndefined();
    expect(parseFieldPermissions('{oops')).toBeUndefined();
    expect(parseFieldPermissions('[]')).toBeUndefined();
    expect(parseFieldPermissions({})).toBeUndefined();
  });

  it('只保留非空字符串权限值', () => {
    expect(
      parseFieldPermissions({ a: 'hidden', b: '', c: 1 } as never),
    ).toEqual({ a: 'hidden' });
  });
});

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

  it('日期/时间按 type 与 range 区分单值与区间', () => {
    const nodes = build([
      { type: 'datePicker', field: 'd1', title: '日期' },
      {
        type: 'datePicker',
        field: 'd2',
        title: '日期区间',
        props: { type: 'daterange' },
      },
      { type: 'timePicker', field: 't1', title: '时间' },
      {
        type: 'timePicker',
        field: 't2',
        title: '时间区间',
        props: { multiple: true },
      },
    ]);
    expect(nodes.map((node) => node.control)).toEqual([
      'date',
      'dateRange',
      'time',
      'timeRange',
    ]);
    expect(nodes.map((node) => node.multiple)).toEqual([
      false,
      true,
      false,
      true,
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

  it('缺少必要配置的选项控件同样降级为 unsupported', () => {
    const nodes = build([
      { type: 'dictSelect', field: 'dict', title: '字典' },
      {
        type: 'remoteSelect',
        field: 'remote',
        title: '远程',
        props: { sourceKey: '1bad' },
      },
      {
        type: 'aTreeSelect',
        field: 'tree',
        title: '树选择',
        options: [{ label: 'A', value: 'a', children: [] }],
      },
      {
        type: 'slider',
        field: 'range',
        title: '区间滑块',
        props: { range: true },
      },
    ]);
    expect(nodes.every((node) => node.control === 'unsupported')).toBe(true);
    expect(nodes.map((node) => node.unsupportedReason)).toEqual([
      '字典选择缺少字典类型配置',
      '远程选择缺少有效的数据源登记键',
      '树形选择的层级数据暂不支持在移动端填写',
      '区间滑块暂不支持在移动端填写',
    ]);
  });

  it('未知控件类型给出带类型名的中文原因', () => {
    const nodes = build([{ type: 'mystery', field: 'x', title: '未知' }]);
    expect(nodes[0]?.control).toBe('unsupported');
    expect(nodes[0]?.unsupportedReason).toBe(
      'mystery 控件暂不支持在移动端填写',
    );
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

describe('evaluateLinkage', () => {
  function linkageNodes() {
    return build([
      {
        type: 'select',
        field: 'type',
        title: '类型',
        options: [{ label: 'A', value: 'a' }],
        control: [
          { condition: '==', method: 'display', rule: ['detail'], value: 'a' },
          { condition: 'notEmpty', method: 'required', rule: ['reason'] },
          {
            condition: 'in',
            method: 'disabled',
            rule: ['amount'],
            value: ['a', 'b'],
          },
        ],
      },
      { type: 'input', field: 'detail', title: '明细' },
      { type: 'input', field: 'reason', title: '事由' },
      { type: 'inputNumber', field: 'amount', title: '金额' },
    ]);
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

  it('空条件：empty / notEmpty', () => {
    const nodes = build([
      {
        type: 'input',
        field: 'src',
        title: '源',
        control: [
          { condition: 'empty', method: 'display', rule: ['t'], value: '' },
        ],
      },
      { type: 'input', field: 't', title: '目标' },
    ]);
    expect(evaluateLinkage(nodes, { src: '' }).t?.hidden).toBe(false);
    expect(evaluateLinkage(nodes, { src: 'x' }).t?.hidden).toBe(true);
  });
});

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
});

describe('stripHiddenFields', () => {
  it('没有权限声明时原样返回', () => {
    const data = { a: 1 };
    expect(stripHiddenFields(data, undefined)).toBe(data);
  });

  it('剥离顶层隐藏字段且不改动入参', () => {
    const data = { a: 1, secret: 'x' };
    const result = stripHiddenFields(data, { secret: 'hidden' });
    expect(result).toEqual({ a: 1 });
    expect(data).toEqual({ a: 1, secret: 'x' });
  });

  it('剥离嵌套路径与数组内每一行的同名字段', () => {
    const result = stripHiddenFields(
      {
        sub: { name: '张三', secret: 'x' },
        rows: [
          { q: 1, secret: 'a' },
          { q: 2, secret: 'b' },
        ],
        other: { secret: 'keep' },
      },
      { 'sub.secret': 'hidden', 'rows.secret': 'hidden' },
    );
    expect(result).toEqual({
      sub: { name: '张三' },
      rows: [{ q: 1 }, { q: 2 }],
      other: { secret: 'keep' },
    });
  });

  it('非 hidden 权限不剥离字段', () => {
    expect(
      stripHiddenFields({ a: 1, b: 2 }, { a: 'readonly', b: 'required' }),
    ).toEqual({ a: 1, b: 2 });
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
