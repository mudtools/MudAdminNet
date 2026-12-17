import type { FlowDocument } from '@mud/workflow/core';

type Translate = (key: string, args?: Record<string, unknown>) => string;

/**
 * 驳回目标可选项：发起人 + 目标节点之前出现过的审批节点（保持设计器遍历顺序）。
 */
export function collectPreceding(
  document: FlowDocument,
  targetId: string,
  t: Translate,
): { label: string; value: string }[] {
  const applicant = document.applicant;
  const applicantOption = {
    label: applicant.name || t('pages.workflow.mimic.approvalPanel.applicant'),
    value: applicant.id,
  };
  if (!targetId) return [applicantOption];

  const result: { label: string; value: string }[] = [];
  function walk(
    steps: FlowDocument['steps'],
    acc: { label: string; value: string }[],
  ): boolean {
    for (const item of steps) {
      if (item.id === targetId) {
        result.push(...acc);
        return true;
      }
      if (item.kind === 'approval') {
        acc.push({ label: item.name, value: item.id });
        continue;
      }
      for (const branch of item.branches) {
        if (walk(branch.steps, [...acc])) return true;
      }
    }
    return false;
  }
  walk(document.steps, [applicantOption]);
  return result.length > 0 ? result : [applicantOption];
}
