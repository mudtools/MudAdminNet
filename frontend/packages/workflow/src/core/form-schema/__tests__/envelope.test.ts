import { readFileSync } from 'node:fs';
import { resolve } from 'node:path';

import { describe, expect, it } from 'vitest';

import { workflowFormControls as controlsManifest } from '../../index.js';
import {
  ALLOWED_TYPES,
  emptyFormRule,
  HIDDEN_DESIGNER_ITEMS,
  parseFormRule,
  stringifyFormRule,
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

describe('表单 Schema 词表与包装', () => {
  it('控件清单与 docs 共享清单一致，白名单由清单派生', () => {
    const shared = JSON.parse(
      readFileSync(
        resolve(
          process.cwd(),
          '../../../docs/contracts/workflow-form-controls.json',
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

  it('解析空内容返回空包装（PC 新建表单）', () => {
    expect(parseFormRule(null)).toEqual(emptyFormRule());
    expect(parseFormRule('   ')).toEqual(emptyFormRule());
  });

  it('APP 运行期用 throw 策略区分空内容', () => {
    expect(() => parseFormRule(undefined, { empty: 'throw' })).toThrow(
      '该流程尚未配置可填写的表单内容。',
    );
    expect(() =>
      parseFormRule('', { empty: 'throw', emptyMessage: '自定义文案' }),
    ).toThrow('自定义文案');
  });

  it('engineVersion 缺省统一为 3.3.6，不再保留空串特例', () => {
    expect(
      parseFormRule(
        JSON.stringify({ schemaVersion: 1, engine: 'form-create', rule: [] }),
      ).engineVersion,
    ).toBe('3.3.6');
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
});
