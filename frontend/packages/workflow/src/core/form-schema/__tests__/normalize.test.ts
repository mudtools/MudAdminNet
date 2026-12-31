/** 设计器产物归一化：$required / effect / 内部键 / 受控属性裁剪。 */

import { describe, expect, it } from 'vitest';

import {
  normalizeFormRule,
  toDesignerRule,
  validateFormRule,
} from '../index.js';

function designerRule(rule: any[]) {
  return {
    schemaVersion: 1,
    engine: 'form-create',
    engineVersion: '3.3.6',
    rule,
    option: {},
  };
}

const uploadRule = (props: Record<string, any>) =>
  ({
    schemaVersion: 1,
    engine: 'form-create',
    engineVersion: '3.3.6',
    rule: [{ type: 'upload', field: 'files', title: '附件', props }],
    option: {},
  }) as any;

const remoteRule = (props: any) =>
  ({
    schemaVersion: 1,
    engine: 'form-create',
    engineVersion: '3.3.6',
    rule: [{ type: 'remoteSelect', field: 'city', title: '城市', props }],
    option: {},
  }) as any;

const billCodeRule = (props?: Record<string, any>) =>
  ({
    schemaVersion: 1,
    engine: 'form-create',
    engineVersion: '3.3.6',
    rule: [
      {
        type: 'billCode',
        field: 'applyNo',
        title: '申请单号',
        ...(props === undefined ? {} : { props }),
      },
      { type: 'input', field: 'reason', title: '事由' },
    ],
    option: {},
  }) as any;

describe('设计器必填与联动归一化', () => {
  it('$required=false 被剔除且不产生必填规则', () => {
    const schema = normalizeFormRule(
      designerRule([
        { type: 'input', field: 'reason', title: '事由', $required: false },
      ]) as any,
    );

    expect(schema.rule[0] as any).not.toHaveProperty('$required');
    expect(schema.rule[0] as any).not.toHaveProperty('validate');
    expect(validateFormRule(schema)).toEqual([]);
  });

  it('$required=true 归一为 validate 必填规则并带默认文案', () => {
    const schema = normalizeFormRule(
      designerRule([
        { type: 'input', field: 'reason', title: '事由', $required: true },
      ]) as any,
    );

    expect(schema.rule[0] as any).not.toHaveProperty('$required');
    expect((schema.rule[0] as any).validate).toEqual([
      { message: '请输入事由', required: true },
    ]);
    expect(validateFormRule(schema)).toEqual([]);
  });

  it('$required 为提示文案时沿用该文案', () => {
    const schema = normalizeFormRule(
      designerRule([
        {
          type: 'input',
          field: 'reason',
          title: '事由',
          $required: '请填写事由',
        },
      ]) as any,
    );

    expect((schema.rule[0] as any).validate).toEqual([
      { message: '请填写事由', required: true },
    ]);
  });

  it('已有 required 规则时不重复追加', () => {
    const schema = normalizeFormRule(
      designerRule([
        {
          type: 'input',
          field: 'reason',
          title: '事由',
          $required: true,
          validate: [{ message: '自定义文案', required: true }],
        },
      ]) as any,
    );

    expect((schema.rule[0] as any).validate).toHaveLength(1);
    expect((schema.rule[0] as any).validate[0].message).toBe('自定义文案');
  });

  it('多条 required 真值在设计器与存储之间往返时收敛为一条', () => {
    const normalized = normalizeFormRule(
      designerRule([
        {
          type: 'input',
          field: 'reason',
          title: '事由',
          validate: [
            { message: '第一条', required: true },
            { required: true },
            { pattern: '^.+$' },
          ],
        },
      ]) as any,
    );
    expect((normalized.rule[0] as any).validate).toEqual([
      { message: '第一条', required: true },
      { pattern: '^.+$' },
    ]);

    const designer = toDesignerRule(normalized);
    expect((designer.rule[0] as any).$required).toBe('第一条');
    expect((designer.rule[0] as any).validate).toEqual([{ pattern: '^.+$' }]);
  });

  it('effect 只保留 required，其余远程数据源与联动被丢弃', () => {
    const schema = normalizeFormRule(
      designerRule([
        {
          type: 'select',
          field: 'city',
          title: '城市',
          effect: { fetch: '/api/city', required: true },
        },
      ]) as any,
    );

    expect(schema.rule[0] as any).not.toHaveProperty('effect');
    expect((schema.rule[0] as any).validate).toEqual([
      { message: '请输入城市', required: true },
    ]);
    expect(validateFormRule(schema)).toEqual([]);
  });
});

describe('设计器内部键清理', () => {
  it('设计器内部键被丢弃，class/id 按契约放行', () => {
    const schema = normalizeFormRule(
      designerRule([
        {
          type: 'input',
          field: 'reason',
          title: '事由',
          class: 'my-input',
          id: 'reason-input',
          name: 'ref_Fxefmwrubhegabc',
          _fc_drag_tag: 'input',
          _fc_id: 'id_Fxefmwrubhegabc',
          __fc__: { id: 1 },
          key: 'k1',
        },
      ]) as any,
    );

    expect(schema.rule[0] as any).not.toHaveProperty('name');
    expect(schema.rule[0] as any).not.toHaveProperty('_fc_drag_tag');
    expect(schema.rule[0] as any).not.toHaveProperty('_fc_id');
    expect(schema.rule[0] as any).not.toHaveProperty('__fc__');
    expect(schema.rule[0] as any).not.toHaveProperty('key');
    expect((schema.rule[0] as any).class).toBe('my-input');
    expect((schema.rule[0] as any).id).toBe('reason-input');
    expect(validateFormRule(schema)).toEqual([]);
  });

  it('设计器校验规则用 mode 描述必填时补齐 required 标记', () => {
    const schema = normalizeFormRule(
      designerRule([
        {
          type: 'input',
          field: 'reason',
          title: '事由',
          validate: [{ mode: 'required', trigger: 'blur', adapter: true }],
        },
      ]) as any,
    );

    expect((schema.rule[0] as any).validate[0].required).toBe(true);
    expect(validateFormRule(schema)).toEqual([]);
  });

  it('危险键不被静默放行，仍由校验器报错', () => {
    const schema = normalizeFormRule(
      designerRule([
        { type: 'input', field: 'reason', title: '事由', hook: 'alert(1)' },
      ]) as any,
    );

    expect(validateFormRule(schema).length).toBeGreaterThan(0);
  });

  it('子表单 props.rule 子规则递归归一化，函数值与内部键被丢弃', () => {
    const schema = normalizeFormRule(
      designerRule([
        {
          type: 'group',
          field: 'items',
          title: '子表单',
          name: 'ref_group',
          $required: false,
          props: {
            title: '第{index}页',
            onBeforeRemove: () => false,
            rule: [
              {
                type: 'input',
                field: 'amount',
                title: '金额',
                name: 'ref_child',
                _fc_drag_tag: 'input',
                $required: true,
              },
            ],
          },
        },
      ]) as any,
    );

    const group = schema.rule[0] as any;
    expect(group).not.toHaveProperty('name');
    expect(group.props).not.toHaveProperty('onBeforeRemove');
    expect(group.props.title).toBe('第{index}页');
    expect(group.props.rule[0]).not.toHaveProperty('name');
    expect(group.props.rule[0]).not.toHaveProperty('_fc_drag_tag');
    expect(group.props.rule[0].validate).toEqual([
      { message: '请输入金额', required: true },
    ]);
    expect(validateFormRule(schema)).toEqual([]);
  });

  it('回填设计器时必填规则还原为 $required 开关', () => {
    const schema = toDesignerRule({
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
      ],
      option: {},
    } as any);

    expect((schema.rule[0] as any).$required).toBe(true);
    expect((schema.rule[0] as any).validate).toBeUndefined();
    const back = normalizeFormRule(schema as any);
    expect((back.rule[0] as any).validate).toEqual([
      { message: '请输入事由', required: true },
    ]);
  });
});

describe('受控属性归一化', () => {
  it('附件只保留受控属性并裁剪取值', () => {
    const schema = normalizeFormRule(
      uploadRule({
        action: '/upload',
        onSuccess: 'fn',
        multiple: false,
        maxCount: 50,
        accept: 'image/*',
        disabled: 'yes',
      }),
    );

    expect((schema.rule[0] as any).props).toEqual({
      multiple: false,
      maxCount: 20,
      accept: 'image/*',
      disabled: false,
    });
    expect(validateFormRule(schema)).toEqual([]);
  });

  it('远程选择只保留受控属性并裁剪登记键', () => {
    const schema = normalizeFormRule(
      remoteRule({
        sourceKey: ' city-list ',
        url: 'https://evil.example/a',
        disabled: true,
        clearable: false,
        placeholder: '请选择城市',
      }),
    );
    expect((schema.rule[0] as any).props).toEqual({
      sourceKey: 'city-list',
      clearable: false,
      disabled: true,
      placeholder: '请选择城市',
    });
    expect(validateFormRule(schema)).toEqual([]);
  });

  it('单据编号只保留受控属性并裁剪规则编码', () => {
    const schema = normalizeFormRule(
      billCodeRule({
        ruleCode: ' LEAVE_APPLY ',
        placeholder: ' 提交后自动生成 ',
        disabled: true,
        action: '/take',
      }),
    );
    expect((schema.rule[0] as any).props).toEqual({
      ruleCode: 'LEAVE_APPLY',
      placeholder: '提交后自动生成',
      disabled: true,
    });
    expect(validateFormRule(schema)).toEqual([]);
  });

  it('单据编号剔除必填规则（取号在服务端，保留会误拦前端提交）', () => {
    const schema = normalizeFormRule({
      ...billCodeRule({ ruleCode: 'LEAVE_APPLY' }),
      rule: [
        {
          type: 'billCode',
          field: 'applyNo',
          $required: true,
          props: { ruleCode: 'LEAVE_APPLY' },
          validate: [{ mode: 'required', message: '请输入单号' }],
        },
      ],
    });
    expect((schema.rule[0] as any).$required).toBeUndefined();
    expect((schema.rule[0] as any).validate).toBeUndefined();
  });
});

describe('校验声明归一化', () => {
  it('设计器 mode 写法转成存储键', () => {
    const schema = normalizeFormRule(
      designerRule([
        {
          type: 'input',
          field: 'sample',
          title: '示例',
          validate: [
            { mode: 'pattern', pattern: '^\\d+$', message: '只能填数字' },
            { mode: 'min', min: 1 },
            { mode: 'notRequired' },
            { mode: 'required', message: '必填' },
          ],
        },
      ]) as any,
    );
    expect((schema.rule[0] as any).validate).toEqual([
      { pattern: '^\\d+$', message: '只能填数字' },
      { min: 1 },
      { required: true, message: '必填' },
    ]);
  });
});
