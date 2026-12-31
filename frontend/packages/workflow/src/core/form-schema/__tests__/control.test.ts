import { readFileSync } from 'node:fs';
import { resolve } from 'node:path';

import { describe, expect, it } from 'vitest';

import {
  CONTROL_CONDITIONS,
  CONTROL_METHODS,
  normalizeFormRule,
  validateFormRule,
} from '../index.js';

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

describe('声明式联动', () => {
  it('词表与共享清单一致，声明式条目可保存', () => {
    const shared = JSON.parse(
      readFileSync(
        resolve(
          process.cwd(),
          '../../../docs/contracts/workflow-form-controls.json',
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
    expect((schema.rule[0] as any).control).toEqual([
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
