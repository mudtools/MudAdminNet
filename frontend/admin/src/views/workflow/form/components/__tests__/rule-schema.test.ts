/* eslint-disable spaced-comment */
/// <reference types="node" />
import { readFileSync } from 'node:fs';
import { resolve } from 'node:path';

import {
  workflowFormControls as controlsManifest,
  validateFieldDescriptor,
  WorkflowFieldDescriptorVersion,
} from '@mud/workflow/core';
import {
  ALLOWED_TYPES,
  applyFieldPermissions,
  BILL_CODE_PROP_KEYS,
  CONTROL_CONDITIONS,
  CONTROL_METHODS,
  emptyFormRule,
  evaluateValidation,
  extractFormFields,
  HIDDEN_DESIGNER_ITEMS,
  normalizeFormRule,
  parseFormRule,
  stringifyFormRule,
  stripHiddenFields,
  toDesignerRule,
  VALIDATE_KEYS,
  VALIDATE_MODES,
  VALIDATE_TRIGGERS,
  VALIDATE_TYPES,
  validateFormRule,
} from '@mud/workflow/views/start';
import { describe, expect, it } from 'vitest';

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
  it('控件清单与 docs 共享清单一致，白名单由清单派生', () => {
    const shared = JSON.parse(
      readFileSync(
        resolve(
          process.cwd(),
          '../../docs/contracts/workflow-form-controls.json',
        ),
        'utf8',
      ),
    );
    expect(controlsManifest).toEqual(shared);
    const openTypes = [
      ...new Set(
        shared.controls
          .filter((control: any) => control.open)
          .flatMap((control: any) => control.types),
      ),
    ].sort();
    expect([...ALLOWED_TYPES].sort()).toEqual(openTypes);
    expect(HIDDEN_DESIGNER_ITEMS).toContain('upload');
  });

  it('字段描述符与 docs 共同 fixture 一致', () => {
    const shared = JSON.parse(
      readFileSync(
        resolve(
          process.cwd(),
          '../../docs/contracts/workflow-form-field-descriptors.json',
        ),
        'utf8',
      ),
    );
    expect(shared.descriptorVersion).toBe(WorkflowFieldDescriptorVersion);
    const schema = {
      ...validRule,
      rule: [
        { type: 'textarea', field: 'reason', title: '请假原因' },
        { type: 'inputNumber', field: 'amount', title: '金额' },
        { type: 'switch', field: 'urgent', title: '紧急' },
        {
          type: 'radio',
          field: 'leaveType',
          title: '请假类型',
          options: [
            { label: '年假', value: 'annual' },
            { label: '病假', value: 'sick' },
            { label: '事假', value: 'personal', disabled: true },
          ],
        },
        { type: 'userSelect', field: 'reviewer', title: '复核人' },
        {
          type: 'userSelect',
          field: 'participants',
          title: '参与人',
          props: { multiple: true },
        },
        {
          type: 'datePicker',
          field: 'range',
          title: '请假日期',
          props: { type: 'daterange', valueFormat: 'YYYY-MM-DD' },
        },
        {
          type: 'dictSelect',
          field: 'sex',
          title: '性别',
          props: { dictType: 'sys_user_gender' },
        },
        {
          type: 'remoteSelect',
          field: 'sourceDept',
          title: '来源部门',
          props: { sourceKey: 'department-options' },
        },
        { type: 'subForm', field: 'details', title: '明细' },
        { type: 'billCode', field: 'billCode', title: '单据编号' },
      ],
    };
    const fields = extractFormFields(schema as any);
    expect(fields).toEqual(shared.fields);
    expect(fields.map(validateFieldDescriptor)).toEqual(
      shared.fields.map(() => null),
    );
  });

  it('解析空内容返回空包装', () => {
    expect(parseFormRule(null)).toEqual(emptyFormRule());
  });

  it('拒绝缺少根契约字段的已存储内容，不静默补默认值', () => {
    expect(() => parseFormRule('{"rule":[]}')).toThrow('schemaVersion');
    expect(() => parseFormRule('{"schemaVersion":1,"rule":[]}')).toThrow(
      'engine',
    );
    expect(() =>
      parseFormRule('{"schemaVersion":"1","engine":"form-create","rule":[]}'),
    ).toThrow('schemaVersion');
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

  it('自定义控件（人员/部门/字典/金额）可保存并提取字段', () => {
    const schema = {
      ...validRule,
      rule: [
        { type: 'userSelect', field: 'owner', props: { handlerType: '用户' } },
        { type: 'deptSelect', field: 'org', props: { multiple: true } },
        {
          type: 'dictSelect',
          field: 'status',
          props: { dictType: 'sys_normal_disable' },
        },
        {
          type: 'inputNumber',
          field: 'total',
          props: { precision: 2, prefix: '¥' },
        },
      ],
    };
    expect(validateFormRule(schema as any)).toEqual([]);
    expect(
      extractFormFields(schema as any).map((item) => item.controlType),
    ).toEqual(['userSelect', 'deptSelect', 'dictSelect', 'inputNumber']);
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

  it('字段权限：required 追加必填校验，路径键支持嵌套字段', () => {
    const schema = applyFieldPermissions(validRule as any, {
      days: 'required',
    });
    expect(schema.rule[1].validate).toEqual(
      expect.arrayContaining([expect.objectContaining({ required: true })]),
    );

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
    expect(applied.rule[0].props.rule[0].props.disabled).toBe(true);
  });

  it('子表单字段路径为 parent.child', () => {
    const schema = {
      ...validRule,
      rule: [
        {
          type: 'subForm',
          field: 'items',
          props: { rule: [{ type: 'input', field: 'name', title: '名称' }] },
        },
      ],
    };
    expect(extractFormFields(schema as any)[1]).toMatchObject({
      field: 'name',
      path: 'items.name',
    });
  });
});

/**
 * 设计器产物 → 存储契约的归一化：
 * form-create 设计器把必填写在 $required、把远程数据源写在 effect，
 * 两者都不是存储契约键，直接落库会被白名单拒绝。
 */
describe('设计器产物归一化', () => {
  function designerRule(rule: any[]) {
    return {
      schemaVersion: 1,
      engine: 'form-create',
      engineVersion: '3.3.6',
      rule,
      option: {},
    };
  }

  it('$required=false 被剔除且不产生必填规则', () => {
    const schema = normalizeFormRule(
      designerRule([
        { type: 'input', field: 'reason', title: '事由', $required: false },
      ]) as any,
    );

    expect(schema.rule[0]).not.toHaveProperty('$required');
    expect(schema.rule[0]).not.toHaveProperty('validate');
    expect(validateFormRule(schema)).toEqual([]);
  });

  it('$required=true 归一为 validate 必填规则并带默认文案', () => {
    const schema = normalizeFormRule(
      designerRule([
        { type: 'input', field: 'reason', title: '事由', $required: true },
      ]) as any,
    );

    expect(schema.rule[0]).not.toHaveProperty('$required');
    expect(schema.rule[0].validate).toEqual([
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

    expect(schema.rule[0].validate).toEqual([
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

    expect(schema.rule[0].validate).toHaveLength(1);
    expect(schema.rule[0].validate[0].message).toBe('自定义文案');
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
    expect(normalized.rule[0].validate).toEqual([
      { message: '第一条', required: true },
      { pattern: '^.+$' },
    ]);

    const designer = toDesignerRule(normalized);
    expect(designer.rule[0].$required).toBe('第一条');
    expect(designer.rule[0].validate).toEqual([{ pattern: '^.+$' }]);
  });

  it('字段权限 required 合并已有必填规则而不重复追加', () => {
    const schema = applyFieldPermissions(validRule as any, {
      reason: 'required',
    });
    expect(schema.rule[0].validate).toEqual([{ required: true }]);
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

    expect(schema.rule[0]).not.toHaveProperty('effect');
    expect(schema.rule[0].validate).toEqual([
      { message: '请输入城市', required: true },
    ]);
    expect(validateFormRule(schema)).toEqual([]);
  });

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

    expect(schema.rule[0]).not.toHaveProperty('name');
    expect(schema.rule[0]).not.toHaveProperty('_fc_drag_tag');
    expect(schema.rule[0]).not.toHaveProperty('_fc_id');
    expect(schema.rule[0]).not.toHaveProperty('__fc__');
    expect(schema.rule[0]).not.toHaveProperty('key');
    expect(schema.rule[0].class).toBe('my-input');
    expect(schema.rule[0].id).toBe('reason-input');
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

    expect(schema.rule[0].validate[0].required).toBe(true);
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

    const group = schema.rule[0];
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
    const schema = toDesignerRule(validRule as any);

    expect(schema.rule[0].$required).toBe(true);
    expect(schema.rule[0].validate).toBeUndefined();
    // 往返后仍能归一回存储契约
    const back = normalizeFormRule(schema as any);
    expect(back.rule[0].validate).toEqual([
      { message: '请输入事由', required: true },
    ]);
  });
});

describe('子表单与嵌套字段', () => {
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
              validate: [{ required: true }],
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
      { type: 'input', field: 'reason', title: '事由' },
    ],
    option: {},
  };

  it('子表单可保存，字段路径按累积 parent.child 提取', () => {
    expect(validateFormRule(subformRule as any)).toEqual([]);
    expect(
      extractFormFields(subformRule as any).map((item) => item.path),
    ).toEqual([
      'items',
      'items.amount',
      'items.meta',
      'items.meta.note',
      'reason',
    ]);
  });

  it('子表单结构约束：子规则只能在 props.rule 且必须是对象数组', () => {
    const cases = [
      {
        ...subformRule,
        rule: [{ type: 'group', field: 'items', children: [] }],
      },
      {
        ...subformRule,
        rule: [{ type: 'input', field: 'reason', props: { rule: [] } }],
      },
      {
        ...subformRule,
        rule: [{ type: 'group', field: 'items', props: { rule: {} } }],
      },
      {
        ...subformRule,
        rule: [{ type: 'group', field: 'items', props: { rule: ['文本'] } }],
      },
      {
        ...subformRule,
        rule: [
          {
            type: 'group',
            field: 'items',
            props: { rule: [{ type: 'html', field: 'raw' }] },
          },
        ],
      },
      { ...subformRule, rule: [{ type: 'group', props: { rule: [] } }] },
    ];
    for (const item of cases) {
      expect(validateFormRule(item as any).length).toBeGreaterThan(0);
    }
  });

  it('不同子表单的同名字段互不冲突，同一层仍拒绝重复', () => {
    const isolated = {
      ...subformRule,
      rule: [
        {
          type: 'group',
          field: 'left',
          props: { rule: [{ type: 'input', field: 'amount' }] },
        },
        {
          type: 'group',
          field: 'right',
          props: { rule: [{ type: 'input', field: 'amount' }] },
        },
      ],
    };
    expect(validateFormRule(isolated as any)).toEqual([]);

    const duplicated = {
      ...subformRule,
      rule: [
        {
          type: 'group',
          field: 'items',
          props: {
            rule: [
              { type: 'input', field: 'amount' },
              { type: 'input', field: 'amount' },
            ],
          },
        },
      ],
    };
    expect(validateFormRule(duplicated as any)).toContain(
      '字段 amount 在同一层级重复',
    );
  });

  it('字段权限子表单路径：readonly 落在子规则 props', () => {
    const applied = applyFieldPermissions(subformRule as any, {
      'items.amount': 'readonly',
      'items.meta.note': 'hidden',
    });
    const children = applied.rule[0].props.rule;
    expect(children[0].props.disabled).toBe(true);
    expect(children[1].props.rule[0].display).toBe(false);
    // 原对象不被修改
    expect((subformRule.rule[0] as any).props.rule[0].props).toBeUndefined();
  });

  it('剥离 hidden 子表单路径按行处理且不修改原数据', () => {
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
});

describe('附件字段受控', () => {
  const uploadRule = (props: Record<string, any>) =>
    ({
      schemaVersion: 1,
      engine: 'form-create',
      engineVersion: '3.3.6',
      rule: [{ type: 'upload', field: 'files', title: '附件', props }],
      option: {},
    }) as any;

  it('归一化只保留受控属性并裁剪取值', () => {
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

    expect(schema.rule[0].props).toEqual({
      multiple: false,
      maxCount: 20,
      accept: 'image/*',
      disabled: false,
    });
    expect(validateFormRule(schema)).toEqual([]);
  });

  it('白名单内属性可保存，脚本/远程地址属性与子节点被拒绝', () => {
    expect(
      validateFormRule(
        uploadRule({
          multiple: true,
          maxCount: 5,
          accept: '',
          disabled: false,
          placeholder: '请上传附件',
        }),
      ),
    ).toEqual([]);

    expect(validateFormRule(uploadRule({ action: '/upload' }))).toContain(
      '字段 files 的附件属性 action 不允许',
    );
    expect(validateFormRule(uploadRule({ onSuccess: 'fn' }))).toContain(
      '字段 files 的附件属性 onSuccess 不允许',
    );
    const withChildren = {
      ...uploadRule({}),
      rule: [{ type: 'upload', field: 'files', children: [] }],
    };
    expect(validateFormRule(withChildren)).toContain(
      '字段 files 是附件控件，不能包含子节点',
    );
  });

  it('hidden 附件字段按路径剥离引用数组', () => {
    const data = {
      files: [{ name: 'a.pdf', ossId: '1' }],
      reason: '事假',
    };
    expect(stripHiddenFields(data, { files: 'hidden' })).toEqual({
      reason: '事假',
    });
  });
});

describe('远程选择', () => {
  const remoteRule = (props: any) =>
    ({
      schemaVersion: 1,
      engine: 'form-create',
      engineVersion: '3.3.6',
      rule: [{ type: 'remoteSelect', field: 'city', title: '城市', props }],
      option: {},
    }) as any;

  it('归一化只保留受控属性并校验登记键格式', () => {
    const schema = normalizeFormRule(
      remoteRule({
        sourceKey: ' city-list ',
        url: 'https://evil.example/a',
        disabled: true,
        clearable: false,
        placeholder: '请选择城市',
      }),
    );
    expect(schema.rule[0].props).toEqual({
      sourceKey: 'city-list',
      clearable: false,
      disabled: true,
      placeholder: '请选择城市',
    });
    expect(validateFormRule(schema)).toEqual([]);
  });

  it('拒绝 URL/未知属性/缺失 sourceKey', () => {
    const cases = [
      remoteRule({ sourceKey: 'https://evil.example/a' }),
      remoteRule({ sourceKey: 'city-list', url: 'https://evil.example/a' }),
      remoteRule({}),
      remoteRule(undefined),
    ];
    for (const item of cases) {
      expect(validateFormRule(item).length).toBeGreaterThan(0);
    }
  });
});

describe('单据编号字段受控', () => {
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

  it('属性词表与共享清单一致，草稿允许空规则编码', () => {
    const shared = JSON.parse(
      readFileSync(
        resolve(
          process.cwd(),
          '../../docs/contracts/workflow-form-controls.json',
        ),
        'utf8',
      ),
    );
    expect([...BILL_CODE_PROP_KEYS].sort()).toEqual(
      [...shared.billCode.keys].sort(),
    );

    expect(validateFormRule(billCodeRule())).toEqual([]);
    expect(
      validateFormRule(
        billCodeRule({
          ruleCode: 'LEAVE_APPLY',
          placeholder: '提交后自动生成',
          disabled: true,
        }),
      ),
    ).toEqual([]);

    const fields = extractFormFields(billCodeRule());
    expect(fields.find((field) => field.field === 'applyNo')?.serverOwned).toBe(
      true,
    );
    expect(fields.find((field) => field.field === 'reason')?.serverOwned).toBe(
      false,
    );
  });

  it('子节点、子表单内、未知属性与非法取值被拒绝', () => {
    expect(validateFormRule(billCodeRule({ action: '/take' }))).toContain(
      '字段 applyNo 的单据编号属性 action 不允许',
    );
    expect(validateFormRule(billCodeRule({ ruleCode: '1 bad' }))).toContain(
      '字段 applyNo 的规则编码非法：仅允许字母/数字/下划线，以字母开头，长度 3~64',
    );
    expect(validateFormRule(billCodeRule({ disabled: 'yes' }))).toContain(
      '字段 applyNo 的 disabled 必须是布尔值',
    );
    expect(validateFormRule(billCodeRule({ placeholder: 1 }))).toContain(
      '字段 applyNo 的占位提示必须是字符串',
    );

    const withChildren = billCodeRule();
    withChildren.rule[0].children = ['文本'];
    expect(validateFormRule(withChildren)).toContain(
      '字段 applyNo 是单据编号控件，不能包含子节点',
    );

    const inSubForm = billCodeRule();
    inSubForm.rule = [
      {
        type: 'group',
        field: 'items',
        props: { rule: [{ type: 'billCode', field: 'applyNo' }] },
      },
    ];
    expect(validateFormRule(inSubForm)).toContain(
      '字段 applyNo 是单据编号控件，不能放在子表单或分组内',
    );
  });

  it('归一化只保留受控属性并裁剪规则编码', () => {
    const schema = normalizeFormRule(
      billCodeRule({
        ruleCode: ' LEAVE_APPLY ',
        placeholder: ' 提交后自动生成 ',
        disabled: true,
        action: '/take',
      }),
    );
    expect(schema.rule[0].props).toEqual({
      ruleCode: 'LEAVE_APPLY',
      placeholder: '提交后自动生成',
      disabled: true,
    });
    expect(validateFormRule(schema)).toEqual([]);
  });

  it('归一化剔除必填规则（取号在服务端，保留会误拦前端提交）', () => {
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
    expect(schema.rule[0].$required).toBeUndefined();
    expect(schema.rule[0].validate).toBeUndefined();
  });
});

describe('声明式联动', () => {
  const controlRule = (control: any) =>
    ({
      schemaVersion: 1,
      engine: 'form-create',
      engineVersion: '3.3.6',
      rule: [
        { type: 'select', field: 'kind', title: '类型', control },
        { type: 'input', field: 'desc', title: '补充' },
      ],
      option: {},
    }) as any;

  it('词表与共享清单一致，声明式条目可保存', () => {
    const shared = JSON.parse(
      readFileSync(
        resolve(
          process.cwd(),
          '../../docs/contracts/workflow-form-controls.json',
        ),
        'utf8',
      ),
    );
    expect([...CONTROL_METHODS].sort()).toEqual(
      [...shared.control.methods].sort(),
    );
    expect([...CONTROL_CONDITIONS].sort()).toEqual(
      [...shared.control.conditions].sort(),
    );

    expect(
      validateFormRule(
        controlRule([
          { value: 'other', rule: ['desc'] },
          {
            value: ['a', 'b'],
            condition: 'in',
            rule: ['desc'],
            method: 'required',
          },
        ]),
      ),
    ).toEqual([]);
  });

  it('归一化丢弃 handle 函数，保留声明式键', () => {
    const schema = normalizeFormRule(
      controlRule([
        {
          value: 'other',
          rule: ['desc'],
          method: 'display',
          handle: () => true,
        },
      ]),
    );
    expect(schema.rule[0].control).toEqual([
      { value: 'other', rule: ['desc'], method: 'display' },
    ]);
    expect(validateFormRule(schema)).toEqual([]);
  });

  it('拒绝非数组/未知键/空目标/词表外 method 与 condition', () => {
    const cases = [
      controlRule({}),
      controlRule(['desc']),
      controlRule([{ rule: ['desc'], handle: 'fn' }]),
      controlRule([{ value: 1, rule: [] }]),
      controlRule([{ value: 1, rule: ['1bad'] }]),
      controlRule([{ value: 1, rule: ['desc'], method: 'onChange' }]),
      controlRule([{ value: 1, rule: ['desc'], condition: 'pattern' }]),
    ];
    for (const item of cases) {
      expect(validateFormRule(item).length).toBeGreaterThan(0);
    }
  });

  it('拒绝同层不存在的目标、自身、重复目标与不匹配的条件值', () => {
    expect(
      validateFormRule(controlRule([{ value: 1, rule: ['missing'] }])),
    ).toContain('字段 kind 的 control 目标字段 missing 在同层不存在');
    expect(
      validateFormRule(controlRule([{ value: 1, rule: ['kind'] }])),
    ).toContain('字段 kind 的 control 目标不能是源字段自身');
    expect(
      validateFormRule(controlRule([{ value: 1, rule: ['desc', 'desc'] }])),
    ).toContain('字段 kind 的 control 目标字段 desc 重复');
    expect(
      validateFormRule(
        controlRule([{ value: 'A', condition: 'in', rule: ['desc'] }]),
      ),
    ).toContain('字段 kind 的 in/notIn 联动 value 必须是数组');
    expect(validateFormRule(controlRule([{ rule: ['desc'] }]))).toContain(
      '字段 kind 的 control 比较条件必须配置 value',
    );
  });

  it('布局 children 按同层校验，子表规则使用独立作用域', () => {
    const schema = {
      schemaVersion: 1,
      engine: 'form-create',
      engineVersion: '3.3.6',
      option: {},
      rule: [
        {
          type: 'fcRow',
          children: [
            {
              type: 'input',
              field: 'kind',
              control: [
                { value: 'other', rule: ['layoutDesc'], method: 'display' },
              ],
            },
            { type: 'input', field: 'layoutDesc' },
          ],
        },
        {
          type: 'subForm',
          field: 'items',
          props: {
            rule: [
              {
                type: 'input',
                field: 'kind',
                control: [{ value: 1, rule: ['amount'], method: 'required' }],
              },
              { type: 'inputNumber', field: 'amount' },
            ],
          },
        },
      ],
    } as any;
    expect(validateFormRule(schema)).toEqual([]);

    schema.rule[0].children[0].control[0].rule = ['amount'];
    expect(validateFormRule(schema)).toContain(
      '字段 kind 的 control 目标字段 amount 在同层不存在',
    );

    schema.rule[0].children[0].control[0].rule = ['layoutDesc'];
    schema.rule[1].props.rule[0].control[0].rule = ['layoutDesc'];
    expect(validateFormRule(schema)).toContain(
      '字段 kind 的 control 目标字段 layoutDesc 在同层不存在',
    );
  });
});

describe('字段校验', () => {
  const validateRule = (validate: any, type = 'input') =>
    ({
      schemaVersion: 1,
      engine: 'form-create',
      engineVersion: '3.3.6',
      rule: [{ type, field: 'sample', title: '示例', validate }],
      option: {},
    }) as any;

  it('词表与共享清单 validate 段一致', () => {
    const shared = JSON.parse(
      readFileSync(
        resolve(
          process.cwd(),
          '../../docs/contracts/workflow-form-controls.json',
        ),
        'utf8',
      ),
    );
    expect([...VALIDATE_KEYS].sort()).toEqual([...shared.validate.keys].sort());
    expect([...VALIDATE_MODES].sort()).toEqual(
      [...shared.validate.modes].sort(),
    );
    expect([...VALIDATE_TYPES].sort()).toEqual(
      [...shared.validate.types].sort(),
    );
    expect([...VALIDATE_TRIGGERS].sort()).toEqual(
      [...shared.validate.triggers].sort(),
    );
  });

  it('规则形状白名单与后端同口径', () => {
    expect(
      validateFormRule(
        validateRule([
          { required: true },
          {
            pattern: '^\\d+$',
            min: 1,
            max: 10,
            message: '提示',
            trigger: ['blur', 'change'],
            type: 'string',
          },
          { mode: 'notRequired' },
        ]),
      ),
    ).toEqual([]);

    const rejects: [any, string][] = [
      [{}, 'validate 必须是数组'],
      [['required'], '校验规则条目必须是对象'],
      [[{ enum: ['a'] }], '包含未允许的键 enum'],
      [[{ mode: 'email' }], '校验方式不支持'],
      [[{ required: 'yes' }], 'required 必须是布尔值'],
      [[{ pattern: 123 }], '正则必须是字符串'],
      [[{ pattern: '(' }], '正则表达式非法'],
      [[{ pattern: '' }], '正则长度必须在'],
      [[{ min: 5, max: 1 }], '最小值不能大于最大值'],
      [[{ min: '1' }], '校验 min 必须是数字'],
      [[{ trigger: 'focus' }], '校验触发方式不支持'],
      [[{ type: 'date' }], '校验类型不支持'],
      [[{ message: 'x'.repeat(300) }], '校验提示必须是 256 字以内'],
    ];
    for (const [validate, message] of rejects) {
      const errors = validateFormRule(validateRule(validate));
      expect(
        errors.some((error) => error.includes(message)),
        JSON.stringify(validate),
      ).toBe(true);
    }
  });

  it('归一化把设计器 mode 写法转成存储键', () => {
    const schema = normalizeFormRule(
      validateRule([
        { mode: 'pattern', pattern: '^\\d+$', message: '只能填数字' },
        { mode: 'min', min: 1 },
        { mode: 'notRequired' },
        { mode: 'required', message: '必填' },
      ]),
    );
    expect(schema.rule[0].validate).toEqual([
      { pattern: '^\\d+$', message: '只能填数字' },
      { min: 1 },
      { required: true, message: '必填' },
    ]);
  });

  it('双端共享用例集（docs/contracts/workflow-form-validation-cases.json）', () => {
    const shared = JSON.parse(
      readFileSync(
        resolve(
          process.cwd(),
          '../../docs/contracts/workflow-form-validation-cases.json',
        ),
        'utf8',
      ),
    );
    expect(shared.cases.length).toBeGreaterThan(0);
    for (const item of shared.cases) {
      const result = evaluateValidation(item.validate, item.value);
      expect(result.valid, item.name).toBe(item.valid);
      if (!item.valid && item.message) {
        expect(result.message, item.name).toContain(item.message);
      }
    }
  });
});
