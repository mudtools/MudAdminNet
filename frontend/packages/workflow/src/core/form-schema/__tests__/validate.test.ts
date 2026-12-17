import { readFileSync } from 'node:fs';
import { resolve } from 'node:path';

import { describe, expect, it } from 'vitest';

import {
  BILL_CODE_PROP_KEYS,
  evaluateValidation,
  extractFormFields,
  VALIDATE_KEYS,
  VALIDATE_MODES,
  VALIDATE_TRIGGERS,
  VALIDATE_TYPES,
  validateFormRule,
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

describe('表单 Schema 结构校验', () => {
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
});

describe('子表单结构约束', () => {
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

  it('子规则只能在 props.rule 且必须是对象数组', () => {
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
          '../../../docs/contracts/workflow-form-controls.json',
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
});

describe('字段校验声明', () => {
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
          '../../../docs/contracts/workflow-form-controls.json',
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

  it('双端共享用例集（docs/contracts/workflow-form-validation-cases.json）', () => {
    const shared = JSON.parse(
      readFileSync(
        resolve(
          process.cwd(),
          '../../../docs/contracts/workflow-form-validation-cases.json',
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
