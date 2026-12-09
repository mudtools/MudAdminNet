import { describe, expect, it } from 'vitest';

import {
  applyConditionableFlag,
  applyServerOwnedFlag,
  CONTROL_TYPE_OPTIONS,
  createFieldDescriptor,
  operatorOptions,
  rederiveFieldDescriptor,
} from '../business-descriptor-fields';

describe('business-descriptor-fields', () => {
  it('控件候选来自清单 types 且去重', () => {
    expect(CONTROL_TYPE_OPTIONS.length).toBeGreaterThan(0);
    const values = CONTROL_TYPE_OPTIONS.map((item) => item.value);
    expect(new Set(values).size).toBe(values.length);
  });

  it('新增字段按控件语义推导值类型与运算符', () => {
    const field = createFieldDescriptor('amount', '金额', 'inputNumber');
    expect(field.valueType).toBe('number');
    expect(field.valueShape).toBe('scalar');
    expect(field.conditionable).toBe(true);
    expect(field.allowedOperators).toEqual(
      expect.arrayContaining(['gt', 'ge', 'lt', 'le', 'eq']),
    );
  });

  it('切换控件保留选项与路径并按新语义重推', () => {
    const base = createFieldDescriptor('leaveType', '请假类型', 'select');
    const withOptions = {
      ...base,
      options: [{ label: '年假', value: 'annual' }],
      path: '/form/leaveType',
      conditionable: true,
    };
    const next = rederiveFieldDescriptor(withOptions, 'radioGroup');
    expect(next.controlType).toBe('radioGroup');
    expect(next.options).toEqual([{ label: '年假', value: 'annual' }]);
    expect(next.path).toBe('/form/leaveType');
    expect(next.conditionable).toBe(true);
  });

  it('服务端托管开启后互斥，关闭按语义恢复', () => {
    const base = createFieldDescriptor('amount', '金额', 'inputNumber');
    const owned = applyServerOwnedFlag(base, true, '托管原因');
    expect(owned.serverOwned).toBe(true);
    expect(owned.conditionable).toBe(false);
    expect(owned.permissionable).toBe(false);
    expect(owned.allowedOperators).toEqual([]);
    expect(owned.unsupportedReason).toBe('托管原因');

    const released = applyServerOwnedFlag(owned, false);
    expect(released.serverOwned).toBe(false);
    expect(released.unsupportedReason).toBeUndefined();
    expect(released.allowedOperators.length).toBeGreaterThan(0);
  });

  it('可条件开关在服务端托管下无效', () => {
    const owned = applyServerOwnedFlag(
      createFieldDescriptor('amount', '金额', 'inputNumber'),
      true,
      '托管原因',
    );
    expect(applyConditionableFlag(owned, true)).toEqual(owned);

    const normal = createFieldDescriptor('remark', '备注', 'textarea');
    const off = applyConditionableFlag(normal, false);
    expect(off.conditionable).toBe(false);
    expect(off.allowedOperators).toEqual([]);
    expect(operatorOptions(off)).toEqual([]);
  });
});
