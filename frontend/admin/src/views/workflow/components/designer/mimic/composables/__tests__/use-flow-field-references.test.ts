import type { FlowDocument, WorkflowFieldDescriptor } from '@mud/workflow/core';

import { flushPromises } from '@vue/test-utils';
import { ref } from 'vue';

import {
  createApprovalStep,
  createEmptyDocument,
  deriveFieldDescriptor,
  serializeConditionAst,
} from '@mud/workflow/core';
import { describe, expect, it, vi } from 'vitest';

import { useFlowFieldReferences } from '../use-flow-field-references';

function buildDocument(): FlowDocument {
  const document = createEmptyDocument();
  document.flowName = '字段引用修复';
  document.flowCode = 'field-ref-fix';
  document.steps = [
    {
      kind: 'branch',
      gateway: 'serial',
      id: 'decision',
      name: '规则集',
      branches: [
        {
          assignments: [{ expression: '1', variable: 'days' }],
          condition: serializeConditionAst({
            children: [
              {
                field: 'formData.amount',
                op: 'compare',
                operator: 'gt',
                value: 10,
              },
            ],
            op: 'all',
          }),
          id: 'rule-1',
          name: '大额',
          steps: [],
        },
        { condition: '', id: 'else', name: '其他情况', steps: [] },
      ],
    },
    {
      ...createApprovalStep('经理'),
      ext: { FormFieldPermissionEnum: '{"amount":"hidden","days":"readonly"}' },
      id: 'approval-1',
    },
  ];
  return document;
}

function setup(descriptors: readonly WorkflowFieldDescriptor[] | undefined) {
  const document = ref<FlowDocument>(buildDocument());
  const fieldDescriptors = ref<readonly WorkflowFieldDescriptor[] | undefined>(
    descriptors,
  );
  const commit = vi.fn((mutator: (draft: FlowDocument) => void) => {
    mutator(document.value);
  });
  const references = useFlowFieldReferences({
    commit,
    document,
    fieldDescriptors,
  });
  return { commit, document, fieldDescriptors, references };
}

const amountField = deriveFieldDescriptor({
  field: 'amount',
  path: 'amount',
  title: '金额',
  type: 'inputNumber',
});

describe('useFlowFieldReferences', () => {
  it('按字段聚合引用节点且去重', () => {
    const { references } = setup([amountField]);
    expect(references.fieldUsage.value.amount?.conditions).toEqual([
      'decision',
    ]);
    expect(references.fieldUsage.value.days?.permissions).toEqual([
      'approval-1',
    ]);
  });

  it('目录未就绪时不报失效引用，就绪后检出未声明字段', async () => {
    const { fieldDescriptors, references } = setup(undefined);
    expect(references.staleFieldRefs.value).toEqual([]);

    fieldDescriptors.value = [amountField];
    await flushPromises();
    expect(references.staleFieldRefs.value.map((item) => item.field)).toEqual([
      'days',
      'days',
    ]);
    expect(references.mappingCandidates.value).toEqual([amountField]);
  });

  it('映射条件引用改写 AST 字段', () => {
    const { commit, document, references } = setup([]);
    const target = references.staleFieldRefs.value.find(
      (item) => item.kind === 'condition',
    );
    if (!target) throw new Error('缺少条件引用');

    references.mapFieldReference(target, 'budget');

    expect(commit).toHaveBeenCalledTimes(1);
    const branch = (document.value.steps[0] as any).branches[0];
    expect(branch.condition).toContain('formData.budget');
    expect(branch.condition).not.toContain('formData.amount');
  });

  it('删除条件引用：单比较分支清空条件', () => {
    const { document, references } = setup([]);
    const target = references.staleFieldRefs.value.find(
      (item) => item.kind === 'condition',
    );
    if (!target) throw new Error('缺少条件引用');
    references.removeFieldReference(target);
    const branch = (document.value.steps[0] as any).branches[0];
    expect(branch.condition).toBe('');
  });

  it('映射字段权限保留原模式并移除旧键', () => {
    const { document, references } = setup([amountField]);
    const target = references.staleFieldRefs.value.find(
      (item) => item.kind === 'permission' && item.field === 'days',
    );
    if (!target) throw new Error('缺少字段权限引用');
    references.mapFieldReference(target, 'amount');

    const step = (document.value.steps as any[]).find(
      (item) => item.id === 'approval-1',
    );
    expect(JSON.parse(step.ext.FormFieldPermissionEnum)).toEqual({
      amount: 'readonly',
    });
  });

  it('全部删除合并为一次提交', () => {
    const { commit, references } = setup([amountField]);
    references.removeAllFieldReferences(references.staleFieldRefs.value);
    expect(commit).toHaveBeenCalledTimes(1);
  });
});
