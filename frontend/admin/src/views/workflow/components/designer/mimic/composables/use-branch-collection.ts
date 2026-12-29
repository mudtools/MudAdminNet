import type { BranchStep } from '@mud/workflow/core';

import { computed } from 'vue';

import { useI18n } from '@mud/ui/locales';
import { Modal } from 'antdv-next';

import { isDefaultBranch } from './flow-step-utils';
import { useFlowEditor } from './use-flow-editor';

type Translate = (key: string, args?: Record<string, unknown>) => string;

/**
 * 分支集合的统一数据源与操作：画布（BranchBlock/BranchRow）与属性面板（BranchPanel）
 * 共用同一份默认分支判定、删除确认、增删与排序逻辑，避免两套实现各自演化。
 */
export function useBranchCollection(step: () => BranchStep | null) {
  const editor = useFlowEditor();
  const { t } = useI18n() as unknown as { t: Translate };

  const current = computed(() => step());
  const branches = computed(() => current.value?.branches ?? []);
  const hasDefault = computed(() =>
    branches.value.some((branch) => isDefaultBranch(branch)),
  );
  const missingDefault = computed(
    () =>
      Boolean(current.value) &&
      current.value?.gateway === 'serial' &&
      !current.value.decision &&
      !hasDefault.value,
  );

  function select(branchId: string, index: number): void {
    editor.select({ type: 'condition', branchId, branchIndex: index });
  }

  function add(): void {
    if (current.value) editor.addBranch(current.value.id);
  }

  function addDefault(): void {
    if (current.value) editor.addDefaultBranch(current.value.id);
  }

  function move(branchId: string, delta: number): void {
    if (!editor.disabled) editor.moveBranch(branchId, delta);
  }

  /** 删除分支：默认条件/else 需二次确认，确认文案与画布行保持一致 */
  function remove(branchId: string): void {
    if (editor.disabled || !current.value) return;
    const branch = branches.value.find((item) => item.id === branchId);
    if (!branch) return;
    if (!isDefaultBranch(branch)) {
      editor.removeCondition(branchId);
      return;
    }
    const decision = Boolean(current.value.decision);
    Modal.confirm({
      title: decision
        ? t('pages.workflow.mimic.branchRow.deleteElseRule')
        : t('pages.workflow.mimic.branchRow.deleteDefault'),
      content: decision
        ? t('pages.workflow.mimic.branchRow.deleteElseContent')
        : t('pages.workflow.mimic.branchRow.deleteDefaultContent'),
      okText: t('pages.common.delete'),
      okType: 'danger',
      cancelText: t('pages.common.cancel'),
      onOk: () => editor.removeCondition(branchId),
    });
  }

  return {
    branches,
    current,
    hasDefault,
    isDefaultBranch,
    missingDefault,
    add,
    addDefault,
    move,
    remove,
    select,
  };
}
