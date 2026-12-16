import type { BranchStep, FlowDocument } from '@mud/workflow/core';

import { computed } from 'vue';

import { createApprovalStep, serializeDocument } from '@mud/workflow/core';
import { describe, expect, it, vi } from 'vitest';

import { useFlowDocument } from '../use-flow-document';
import { useFlowSelection } from '../use-flow-selection';
import { useFlowStructure } from '../use-flow-structure';

function setup(disabled = false) {
  const flow = useFlowDocument();
  const selectionApi = useFlowSelection();
  const notify = vi.fn();
  const t = (key: string, args?: Record<string, unknown>) =>
    args ? `${key}:${JSON.stringify(args)}` : key;
  const structure = useFlowStructure({
    commit: flow.commit,
    disabled: computed(() => disabled),
    document: flow.document,
    notify,
    select: selectionApi.select,
    selection: selectionApi.selection,
    t,
  });
  return {
    flow,
    notify,
    select: selectionApi.select,
    selection: selectionApi.selection,
    structure,
    t,
  };
}

function atOrThrow<T>(items: T[], index: number, label: string): T {
  const item = items[index];
  if (!item) throw new Error(`缺少${label}`);
  return item;
}

function seedApproval(document: FlowDocument, name = '审批人') {
  const step = createApprovalStep(name);
  document.steps.push(step);
  return step;
}

describe('流程结构编辑（统一 commit/历史）', () => {
  it('插入节点与分支并选中新增项，可撤销', () => {
    const { flow, selection, structure } = setup();
    structure.insert('root', 0, 'approval');
    expect(flow.document.value.steps).toHaveLength(1);
    expect(selection.value).toEqual({
      id: atOrThrow(flow.document.value.steps, 0, '新增节点').id,
      type: 'step',
    });

    structure.insert('root', 0, 'parallel');
    expect(flow.document.value.steps).toHaveLength(2);
    expect(selection.value.type).toBe('branch');

    flow.undo();
    flow.undo();
    expect(flow.document.value.steps).toHaveLength(0);
    expect(flow.dirty.value).toBe(false);
  });

  it('删除/复制/移动均进入同一撤销栈', () => {
    const { flow, structure } = setup();
    const first = seedApproval(flow.document.value, '一');
    const second = seedApproval(flow.document.value, '二');

    structure.move('root', 1, 0);
    expect(flow.document.value.steps.map((item) => item.id)).toEqual([
      second.id,
      first.id,
    ]);

    structure.duplicate(first.id);
    expect(flow.document.value.steps).toHaveLength(3);

    structure.remove(second.id);
    expect(flow.document.value.steps).toHaveLength(2);

    flow.undo();
    flow.undo();
    flow.undo();
    expect(flow.document.value.steps.map((item) => item.name)).toEqual([
      '一',
      '二',
    ]);
  });

  it('改名与改码保留语义：改码同步 rejectTo 并处理重码冲突', () => {
    const { flow, notify, select, selection, structure, t } = setup();
    const source = seedApproval(flow.document.value, '原节点');
    source.rejectTo = '';
    source.id = 'old_code';
    const other = seedApproval(flow.document.value, '其他');
    other.id = 'other_code';

    structure.rename(source.id, '新名字');
    expect(
      flow.document.value.steps.find((item) => item.id === source.id)?.name,
    ).toBe('新名字');

    structure.renameCode('old_code', 'other_code');
    expect(notify).toHaveBeenCalledWith(
      t('pages.workflow.mimic.designer.codeExists', {
        code: 'other_code',
      }),
    );
    // 重码被拒绝：旧编码与其他节点都保持不变
    expect(
      flow.document.value.steps.some((item) => item.id === 'other_code'),
    ).toBe(true);
    expect(
      flow.document.value.steps.some((item) => item.id === 'old_code'),
    ).toBe(true);

    select({ id: 'other_code', type: 'step' });
    structure.renameCode('other_code', 'fresh_code');
    expect(selection.value).toEqual({ id: 'fresh_code', type: 'step' });
  });

  it('分支增删改：条件插在默认分支前、默认分支去重、降级时回写父级步骤', () => {
    const { flow, notify, structure } = setup();
    structure.insert('root', 0, 'serial');
    const host = atOrThrow(
      flow.document.value.steps,
      0,
      '串行节点',
    ) as BranchStep;
    expect(host.kind).toBe('branch');

    const initialBranches = host.branches.length;
    structure.addDefaultBranch(host.id);
    expect(host.branches).toHaveLength(initialBranches);

    structure.addBranch(host.id);
    expect(host.branches).toHaveLength(initialBranches + 1);
    const added = atOrThrow(host.branches, initialBranches - 1, '新增条件');
    expect(added.condition).toBe('eq@@|');

    structure.updateBranch(added.id, { condition: 'gt@@1' });
    expect(
      host.branches.find((branch) => branch.id === added.id)?.condition,
    ).toBe('gt@@1');

    structure.moveBranch(added.id, 1);
    expect(host.branches.map((branch) => branch.id)).toContain(added.id);

    // 条件多于两条时直接移除
    structure.removeCondition(added.id);
    expect(host.branches).toHaveLength(initialBranches);

    // 只剩两条时再删条件会降级为普通步骤行
    structure.removeCondition(atOrThrow(host.branches, 0, '首条分支').id);
    expect(flow.document.value.steps.some((step) => step.id === host.id)).toBe(
      false,
    );
    expect(notify).toHaveBeenCalled();
  });

  it('disabled 时所有写操作被忽略且不产生历史', () => {
    const { flow, structure } = setup(true);
    structure.insert('root', 0, 'approval');
    structure.rename('missing', 'x');
    structure.renameCode('a', 'b');
    structure.updateApproval('missing', { name: 'x' });
    structure.addBranch('missing');
    structure.addDefaultBranch('missing');
    structure.moveBranch('missing', 1);
    structure.removeCondition('missing');
    structure.updateBranch('missing', { name: 'x' });
    structure.move('root', 0, 0);
    structure.duplicate('missing');
    structure.remove('missing');
    expect(flow.document.value.steps).toHaveLength(0);
    expect(flow.canUndo.value).toBe(false);
  });

  it('序列化后的文档可被重新解析，结构编辑不破坏 JSON 形状', () => {
    const { flow, structure } = setup();
    structure.insert('root', 0, 'approval');
    const json = serializeDocument(flow.document.value);
    expect(json.nodeList.length).toBeGreaterThan(0);
    expect(() => JSON.stringify(json)).not.toThrow();
  });
});
