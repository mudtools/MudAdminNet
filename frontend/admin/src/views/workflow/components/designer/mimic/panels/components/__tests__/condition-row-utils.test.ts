import type { WorkflowFieldDescriptor } from '@mud/workflow/core';

import { serializeConditionAst, walkConditionAst } from '@mud/workflow/core';
import { describe, expect, it } from 'vitest';

import {
  conditionCompareOf,
  conditionDescriptorOf,
  conditionFieldOptions,
  conditionOperatorOptions,
  conditionRowError,
  flattenConditionAst,
} from '../condition-row-utils';

const amount: WorkflowFieldDescriptor = {
  allowedOperators: ['eq', 'gt', 'lt'],
  conditionable: true,
  controlType: 'inputNumber',
  field: 'amount',
  path: 'amount',
  permissionable: true,
  serverOwned: false,
  title: '金额',
  valueType: 'number',
  valueShape: 'singleSelect',
};

describe('condition-row-utils', () => {
  it('按字段路径解析表单字段与系统变量', () => {
    expect(conditionDescriptorOf('formData.amount', [amount])).toBe(amount);
    expect(conditionDescriptorOf('formData.missing', [amount])).toBeUndefined();
    const system = conditionDescriptorOf('initiator', []);
    expect(system ? system.path : '').toContain('initiator');
  });

  it('字段选项包含可条件字段并保留当前字段兜底', () => {
    const options = conditionFieldOptions(
      'formData.amount',
      [amount],
      (value) => `当前字段：${value}`,
    );
    expect(options.some((item) => item.value === 'formData.amount')).toBe(true);
    expect(
      conditionFieldOptions(
        'formData.unknown',
        [amount],
        (value) => `当前字段：${value}`,
      ).some((item) => item.value === 'formData.unknown'),
    ).toBe(true);
  });

  it('运算符选项来自描述符白名单', () => {
    expect(conditionOperatorOptions(amount).map((item) => item.value)).toEqual([
      'eq',
      'gt',
      'lt',
    ]);
    expect(conditionOperatorOptions(undefined)).toEqual([]);
  });

  it('行级校验覆盖缺失字段、运算符与取值形状', () => {
    expect(
      conditionRowError(
        { key: 'a', field: '', operator: 'eq', value: null },
        undefined,
      ),
    ).toBeNull();
    expect(
      conditionRowError(
        { key: 'a', field: 'formData.amount', operator: 'in', value: null },
        amount,
      )?.code,
    ).toBe('operator-unsupported');
    expect(
      conditionRowError(
        { key: 'a', field: 'formData.amount', operator: 'gt', value: null },
        amount,
      )?.code,
    ).toBe('value-empty');
    expect(
      conditionRowError(
        { key: 'a', field: 'formData.amount', operator: 'gt', value: 'abc' },
        amount,
      )?.code,
    ).toBe('type-mismatch');
    expect(
      conditionRowError(
        { key: 'a', field: 'formData.amount', operator: 'gt', value: 3 },
        amount,
      ),
    ).toBeNull();
  });

  it('空字段或空值不能构造比较节点', () => {
    expect(
      conditionCompareOf({ key: 'a', field: '', operator: 'eq', value: 1 }),
    ).toBeNull();
    expect(
      conditionCompareOf({
        key: 'a',
        field: 'formData.amount',
        operator: 'eq',
        value: null,
      }),
    ).toBeNull();
    expect(
      conditionCompareOf({
        key: 'a',
        field: 'formData.amount',
        operator: 'eq',
        value: 1,
      })?.op,
    ).toBe('compare');
  });

  it('单个比较与「且/或」组可展开，嵌套组降级为高级模式', () => {
    const single = serializeConditionAst({
      field: 'formData.amount',
      op: 'compare',
      operator: 'gt',
      value: 1,
    });
    const group = serializeConditionAst({
      children: [
        { field: 'formData.amount', op: 'compare', operator: 'gt', value: 1 },
        { field: 'formData.amount', op: 'compare', operator: 'lt', value: 9 },
      ],
      op: 'any',
    });
    const nested = serializeConditionAst({
      children: [
        {
          children: [
            {
              field: 'formData.amount',
              op: 'compare',
              operator: 'gt',
              value: 1,
            },
          ],
          op: 'all',
        },
      ],
      op: 'all',
    });

    expect(flattenConditionAst(decode(single))?.compares).toHaveLength(1);
    const flat = flattenConditionAst(decode(group));
    expect(flat?.join).toBe('any');
    expect(flat?.compares).toHaveLength(2);
    expect(flattenConditionAst(decode(nested))).toBeNull();

    // 展开后的比较节点与 core 遍历结果一致，保证校验链可用。
    const compares = flat?.compares ?? [];
    const walked: string[] = [];
    for (const compare of compares) {
      walkConditionAst(compare, (node) => walked.push(node.field));
    }
    expect(walked).toEqual(['formData.amount', 'formData.amount']);
  });
});

function decode(raw: string) {
  // 复用 core 的解码入口，避免测试自行解析信封。
  const body = raw.slice('condition-v1@@'.length);
  return JSON.parse(body) as Parameters<typeof flattenConditionAst>[0];
}
