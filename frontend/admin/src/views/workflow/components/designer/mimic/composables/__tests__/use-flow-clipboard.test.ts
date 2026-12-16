import type { BranchStep } from '@mud/workflow/core';

import { computed } from 'vue';

import { createApprovalStep } from '@mud/workflow/core';
import { describe, expect, it, vi } from 'vitest';

import { useFlowClipboard } from '../use-flow-clipboard';
import { useFlowDocument } from '../use-flow-document';
import { useFlowSelection } from '../use-flow-selection';
import { useFlowStructure } from '../use-flow-structure';

function atOrThrow<T>(items: T[], index: number, label: string): T {
  const item = items[index];
  if (!item) throw new Error(`缺少${label}`);
  return item;
}

function setup(disabled = false) {
  const flow = useFlowDocument();
  const selectionApi = useFlowSelection();
  const notify = vi.fn();
  const t = (key: string, args?: Record<string, unknown>) =>
    args ? `${key}:${JSON.stringify(args)}` : key;
  const deps = {
    commit: flow.commit,
    disabled: computed(() => disabled),
    document: flow.document,
    notify,
    select: selectionApi.select,
    selection: selectionApi.selection,
    t,
  };
  const structure = useFlowStructure(deps);
  const clipboard = useFlowClipboard({ ...deps, structure });
  return {
    clipboard,
    flow,
    notify,
    selection: selectionApi.selection,
    structure,
  };
}

describe('流程剪贴板', () => {
  it('未选中节点时复制给出提示且不写剪贴板', () => {
    const { clipboard, notify } = setup();
    clipboard.copySelected();
    expect(clipboard.clipboard.value).toBeNull();
    expect(notify).toHaveBeenCalledWith(
      'pages.workflow.mimic.designer.copyNeedSelect',
    );
  });

  it('复制所选后可粘贴为新节点，且粘贴进入统一撤销栈', () => {
    const { clipboard, flow, selection, structure } = setup();
    structure.insert('root', 0, 'approval');
    const source = atOrThrow(flow.document.value.steps, 0, '源节点');
    selection.value = { id: source.id, type: 'step' };

    clipboard.copySelected();
    expect(clipboard.clipboard.value?.id).toBe(source.id);

    clipboard.pasteClipboard();
    expect(flow.document.value.steps).toHaveLength(2);
    const inserted = atOrThrow(flow.document.value.steps, 1, '粘贴节点');
    expect(inserted.id).not.toBe(source.id);
    expect(selection.value).toEqual({ id: inserted.id, type: 'step' });

    flow.undo();
    expect(flow.document.value.steps).toHaveLength(1);
  });

  it('空剪贴板粘贴与禁用态操作被拦截', () => {
    const { clipboard, notify } = setup();
    clipboard.pasteClipboard();
    expect(notify).toHaveBeenCalledWith(
      'pages.workflow.mimic.designer.clipboardEmpty',
    );

    const disabled = setup(true);
    const source = createApprovalStep('禁用态节点');
    disabled.flow.document.value.steps.push(source);
    disabled.selection.value = { id: source.id, type: 'step' };
    disabled.clipboard.copySelected();
    disabled.clipboard.pasteClipboard();
    expect(disabled.flow.document.value.steps).toHaveLength(1);
  });

  it('复制所选只允许审批节点，删除所选覆盖节点与条件', () => {
    const { clipboard, flow, notify, selection, structure } = setup();
    structure.insert('root', 0, 'parallel');
    const branch = atOrThrow(
      flow.document.value.steps,
      0,
      '分支节点',
    ) as BranchStep;
    selection.value = { id: branch.id, type: 'branch' };
    clipboard.duplicateSelected();
    expect(notify).toHaveBeenCalledWith(
      'pages.workflow.mimic.designer.duplicateNeedApproval',
    );
    expect(flow.document.value.steps).toHaveLength(1);

    structure.insert('root', 0, 'approval');
    const approval = atOrThrow(flow.document.value.steps, 0, '审批节点');
    selection.value = { id: approval.id, type: 'step' };
    clipboard.duplicateSelected();
    expect(flow.document.value.steps).toHaveLength(3);

    selection.value = { id: approval.id, type: 'step' };
    clipboard.removeSelected();
    expect(flow.document.value.steps).toHaveLength(2);
    expect(atOrThrow(flow.document.value.steps, 1, '剩余节点').id).toBe(
      branch.id,
    );

    selection.value = {
      branchId: atOrThrow(branch.branches, 0, '条件分支').id,
      branchIndex: 0,
      type: 'condition',
    };
    clipboard.removeSelected();
    // 两条分支时移除条件会降级为普通步骤行
    expect(
      flow.document.value.steps.some((step) => step.id === branch.id),
    ).toBe(false);
  });
});
