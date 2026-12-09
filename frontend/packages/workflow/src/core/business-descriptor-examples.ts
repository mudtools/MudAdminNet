/**
 * 内置业务描述符示例：供结构化编辑器的「填充示例」使用。
 *
 * 字段集与后端安装种子 WorkflowDemoFormDescriptor 对齐，
 * 跨语言一致性由本模块单测与后端测试以同一组字面量各自断言。
 */
import type {
  WorkflowBusinessFormDescriptorInput,
  WorkflowBusinessFormFieldDescriptor,
} from '@mud/contracts/workflow';

import type { WorkflowConditionOperator } from './form-field-descriptor.js';

import { deriveFieldDescriptor } from './form-field-descriptor.js';

/** 示例字段名集合（顺序稳定），与后端种子保持一致。 */
export const BUSINESS_DESCRIPTOR_EXAMPLE_FIELDS = [
  'leaveType',
  'startDate',
  'endDate',
  'leaveDays',
  'remark',
] as const;

function withOperators(
  descriptor: WorkflowBusinessFormFieldDescriptor,
  operators: readonly WorkflowConditionOperator[],
): WorkflowBusinessFormFieldDescriptor {
  return { ...descriptor, allowedOperators: [...operators] };
}

/**
 * 生成一份全新的示例输入（每次调用独立副本，编辑态可直接安全修改）。
 * 运算符在控件推导默认值之上按示例场景收敛，用户可再手工覆盖。
 */
export function createBusinessFormDescriptorExample(): WorkflowBusinessFormDescriptorInput {
  return {
    schemaVersion: 1,
    engine: 'business-descriptor',
    fields: [
      withOperators(
        deriveFieldDescriptor({
          field: 'leaveType',
          title: '请假类型',
          type: 'select',
          options: [
            { label: '年假', value: 'annual' },
            { label: '事假', value: 'personal' },
          ],
        }),
        ['eq', 'ne', 'in', 'notIn'],
      ),
      withOperators(
        deriveFieldDescriptor({
          field: 'startDate',
          title: '开始日期',
          type: 'datePicker',
        }),
        ['eq', 'ne', 'ge', 'le'],
      ),
      withOperators(
        deriveFieldDescriptor({
          field: 'endDate',
          title: '结束日期',
          type: 'datePicker',
        }),
        ['eq', 'ne', 'ge', 'le'],
      ),
      deriveFieldDescriptor({
        field: 'leaveDays',
        title: '请假天数',
        type: 'inputNumber',
      }),
      withOperators(
        deriveFieldDescriptor({
          field: 'remark',
          title: '备注',
          type: 'textarea',
        }),
        ['like', 'notLike'],
      ),
    ],
  };
}
