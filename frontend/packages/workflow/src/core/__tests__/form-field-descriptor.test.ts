import { describe, expect, it } from 'vitest';

import {
  deriveFieldDescriptor,
  formFieldReference,
  validateFieldDescriptor,
} from '../form-field-descriptor.js';

describe('字段描述符', () => {
  it('按控件语义派生类型、形状与运算符，不按字段名猜类型', () => {
    expect(
      deriveFieldDescriptor({ field: 'text', title: '文本', type: 'input' }),
    ).toMatchObject({
      allowedOperators: ['eq', 'ne', 'gt', 'ge', 'lt', 'le', 'like', 'notLike'],
      conditionable: true,
      valueShape: 'scalar',
      valueType: 'string',
    });
    expect(
      deriveFieldDescriptor({
        field: 'text',
        title: '数字',
        type: 'inputNumber',
      }),
    ).toMatchObject({ valueType: 'number', valueShape: 'scalar' });
    expect(
      deriveFieldDescriptor({ field: 'flag', title: '开关', type: 'switch' }),
    ).toMatchObject({ allowedOperators: ['eq', 'ne'], valueType: 'boolean' });
  });

  it('静态选项只保留 JSON 标量并标记禁用项', () => {
    const field = deriveFieldDescriptor({
      field: 'leaveType',
      options: [
        { label: '年假', value: 'annual' },
        { label: '停用', value: '0', disabled: true },
        { label: '对象', value: { id: 1 } },
      ],
      title: '请假类型',
      type: 'radio',
    });
    expect(field.options).toEqual([
      { label: '年假', value: 'annual' },
      { label: '停用', value: '0', disabled: true },
    ]);
    expect(field.optionSource).toEqual({ kind: 'static' });
    expect(field.valueShape).toBe('singleSelect');
  });

  it('静态选项按真实标量类型派生值类型并拒绝混合类型', () => {
    expect(
      deriveFieldDescriptor({
        field: 'priority',
        options: [
          { label: '低', value: 1 },
          { label: '高', value: 2 },
        ],
        type: 'select',
      }),
    ).toMatchObject({ valueType: 'number' });
    expect(
      deriveFieldDescriptor({
        field: 'confirmed',
        options: [
          { label: '是', value: true },
          { label: '否', value: false },
        ],
        type: 'radio',
      }),
    ).toMatchObject({ valueType: 'boolean' });
    const mixed = deriveFieldDescriptor({
      field: 'mixed',
      options: [
        { label: '数字', value: 1 },
        { label: '文本', value: '1' },
      ],
      type: 'select',
    });
    expect(validateFieldDescriptor(mixed)).toContain('类型必须一致');
  });

  it('字典与远程只保存来源，不复制动态选项', () => {
    const dict = deriveFieldDescriptor({
      field: 'sex',
      options: [{ label: '男', value: '1' }],
      props: { dictType: 'sys_user_gender' },
      title: '性别',
      type: 'dictSelect',
    });
    expect(dict.optionSource).toEqual({
      kind: 'dict',
      dictType: 'sys_user_gender',
    });
    expect(dict.options).toBeUndefined();

    const remote = deriveFieldDescriptor({
      field: 'sourceDept',
      props: { sourceKey: 'department-options' },
      title: '来源部门',
      type: 'remoteSelect',
    });
    expect(remote.optionSource).toEqual({
      kind: 'remote',
      sourceKey: 'department-options',
    });
    expect(remote.valueType).toBe('dept');
  });

  it('多选、日期区间与不可条件字段使用声明式语义', () => {
    expect(
      deriveFieldDescriptor({
        field: 'participants',
        props: { multiple: true },
        title: '参与人',
        type: 'userSelect',
      }),
    ).toMatchObject({
      allowedOperators: ['in', 'notIn'],
      multiple: true,
      valueShape: 'multiSelect',
      valueType: 'user',
    });
    expect(
      deriveFieldDescriptor({
        field: 'range',
        props: { type: 'daterange', valueFormat: 'YYYY-MM-DD' },
        title: '日期',
        type: 'datePicker',
      }),
    ).toMatchObject({
      allowedOperators: ['between', 'notBetween'],
      valueShape: 'range',
      valueType: 'date',
    });
    expect(
      deriveFieldDescriptor(
        { field: 'note', title: '备注', type: 'input' },
        { insideSubForm: true },
      ),
    ).toMatchObject({ allowedOperators: [], conditionable: false });
    expect(
      deriveFieldDescriptor({ field: 'files', title: '附件', type: 'upload' }),
    ).toMatchObject({ conditionable: false, permissionable: true });
    expect(
      deriveFieldDescriptor({
        field: 'billCode',
        title: '单号',
        type: 'billCode',
      }),
    ).toMatchObject({
      conditionable: false,
      permissionable: false,
      serverOwned: true,
    });
  });

  it('拒绝原型键、非法值类型和动态来源夹带静态选项', () => {
    const valid = deriveFieldDescriptor({
      field: 'amount',
      title: '金额',
      type: 'inputNumber',
    });
    expect(validateFieldDescriptor(valid)).toBeNull();
    expect(
      validateFieldDescriptor({ ...valid, path: '__proto__.amount' }),
    ).toContain('字段路径');
    expect(
      validateFieldDescriptor({ ...valid, valueType: 'integer' }),
    ).toContain('值类型');
    expect(
      validateFieldDescriptor({
        ...valid,
        optionSource: { kind: 'remote', sourceKey: 'city-list' },
        options: [{ label: '杭州', value: '330100' }],
      }),
    ).toContain('不得复制');
  });

  it('表单条件引用统一添加 formData 前缀', () => {
    expect(formFieldReference('items.name')).toBe('formData.items.name');
  });
});
