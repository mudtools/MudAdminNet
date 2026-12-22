import type { FlowDocument } from '../model/types.js';

import { describe, expect, it } from 'vitest';

import { serializeConditionAst } from '../condition-ast.js';
import { collectFieldReferences } from '../model/field-references.js';
import { createApprovalStep, createEmptyDocument } from '../model/types.js';

function document(): FlowDocument {
  const doc = createEmptyDocument();
  doc.flowName = '字段引用';
  doc.flowCode = 'field-refs';
  doc.steps = [
    {
      kind: 'branch',
      id: 'decision',
      gateway: 'serial',
      name: '规则集',
      branches: [
        {
          id: 'rule-1',
          name: '大额',
          condition: serializeConditionAst({
            children: [
              {
                field: 'formData.amount',
                op: 'compare',
                operator: 'gt',
                value: 10,
              },
              {
                field: 'businessId',
                op: 'compare',
                operator: 'eq',
                value: 'b-1',
              },
            ],
            op: 'all',
          }),
          assignments: [{ expression: '1', variable: 'days' }],
          steps: [],
        },
        { id: 'else', name: '其他情况', condition: '', steps: [] },
      ],
    },
    {
      ...createApprovalStep('经理'),
      id: 'approval-1',
      ext: { FormFieldPermissionEnum: '{"amount":"hidden","days":"readonly"}' },
    },
  ];
  return doc;
}

describe('collectFieldReferences', () => {
  it('聚合条件 / 赋值 / 字段权限三类引用，并排除系统变量', () => {
    const references = collectFieldReferences(document());
    expect(references).toEqual([
      {
        branchId: 'rule-1',
        field: 'amount',
        kind: 'condition',
        stepId: 'decision',
      },
      {
        branchId: 'rule-1',
        field: 'days',
        kind: 'assignment',
        stepId: 'decision',
      },
      { field: 'amount', kind: 'permission', stepId: 'approval-1' },
      { field: 'days', kind: 'permission', stepId: 'approval-1' },
    ]);
  });

  it('空文档返回空清单', () => {
    expect(collectFieldReferences(createEmptyDocument())).toEqual([]);
  });
});
