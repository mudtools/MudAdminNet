import type { WorkflowBusinessFormDescriptorInput } from '@mud/contracts/workflow';

import { describe, expect, it } from 'vitest';

import {
  BUSINESS_DESCRIPTOR_EXAMPLE_FIELDS,
  createBusinessFormDescriptorExample,
} from '../business-descriptor-examples.js';
import { validateBusinessFormDescriptorInput } from '../form-binding.js';

describe('内置业务描述符示例', () => {
  it('字段集与后端安装种子对齐（同一组字面量）', () => {
    const example = createBusinessFormDescriptorExample();
    expect(example.fields.map((field) => field.field)).toEqual([
      ...BUSINESS_DESCRIPTOR_EXAMPLE_FIELDS,
    ]);
    expect([...BUSINESS_DESCRIPTOR_EXAMPLE_FIELDS]).toEqual([
      'leaveType',
      'startDate',
      'endDate',
      'leaveDays',
      'remark',
    ]);
  });

  it('示例是合法的编辑态输入（无 route）', () => {
    const example: WorkflowBusinessFormDescriptorInput =
      createBusinessFormDescriptorExample();
    expect(validateBusinessFormDescriptorInput(example)).toBeNull();
    expect('route' in example).toBe(false);
  });

  it('示例运算符符合示例场景约定', () => {
    const fields = createBusinessFormDescriptorExample().fields;
    const byName = new Map(fields.map((field) => [field.field, field]));
    expect(byName.get('leaveType')?.allowedOperators).toEqual([
      'eq',
      'ne',
      'in',
      'notIn',
    ]);
    expect(byName.get('startDate')?.allowedOperators).toEqual([
      'eq',
      'ne',
      'ge',
      'le',
    ]);
    expect(byName.get('leaveDays')?.allowedOperators).toEqual([
      'eq',
      'ne',
      'gt',
      'ge',
      'lt',
      'le',
    ]);
    expect(byName.get('remark')?.allowedOperators).toEqual(['like', 'notLike']);
  });

  it('每次调用返回独立副本，可安全编辑', () => {
    const first = createBusinessFormDescriptorExample();
    if (!first.fields[0]) throw new Error('示例缺少首字段');
    first.fields[0].title = '被修改';
    const second = createBusinessFormDescriptorExample();
    expect(second.fields[0]?.title).toBe('请假类型');
  });
});
