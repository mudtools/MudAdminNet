import { readFileSync } from 'node:fs';
import { resolve } from 'node:path';

import { describe, expect, it } from 'vitest';

import {
  validateFieldDescriptor,
  WorkflowFieldDescriptorVersion,
} from '../../form-field-descriptor.js';
import { extractFormFields } from '../index.js';

describe('字段提取', () => {
  it('字段描述符与 docs 共同 fixture 一致', () => {
    const shared = JSON.parse(
      readFileSync(
        resolve(
          process.cwd(),
          '../../../docs/contracts/workflow-form-field-descriptors.json',
        ),
        'utf8',
      ),
    );
    expect(shared.descriptorVersion).toBe(WorkflowFieldDescriptorVersion);
    const schema = {
      schemaVersion: 1,
      engine: 'form-create',
      engineVersion: '3.3.6',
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
      option: {},
    };
    const fields = extractFormFields(schema as any);
    expect(fields).toEqual(shared.fields);
    expect(fields.map(validateFieldDescriptor)).toEqual(
      shared.fields.map(() => null),
    );
  });

  it('子表单字段路径按累积 parent.child 提取', () => {
    const schema = {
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
    expect(extractFormFields(schema as any).map((item) => item.path)).toEqual([
      'items',
      'items.amount',
      'items.meta',
      'items.meta.note',
      'reason',
    ]);
  });

  it('单据编号为服务端所有，普通字段不是', () => {
    const schema = {
      schemaVersion: 1,
      engine: 'form-create',
      engineVersion: '3.3.6',
      rule: [
        {
          type: 'billCode',
          field: 'applyNo',
          title: '申请单号',
          props: { ruleCode: 'LEAVE_APPLY' },
        },
        { type: 'input', field: 'reason', title: '事由' },
      ],
      option: {},
    };
    const fields = extractFormFields(schema as any);
    expect(fields.find((field) => field.field === 'applyNo')?.serverOwned).toBe(
      true,
    );
    expect(fields.find((field) => field.field === 'reason')?.serverOwned).toBe(
      false,
    );
  });
});
