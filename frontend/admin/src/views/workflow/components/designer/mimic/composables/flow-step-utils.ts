import type { ApprovalStep, Branch, FlowStep } from '@mud/workflow/core';

import { branchEndCode, newNodeCode } from '@mud/workflow/core';

/** 收集全流程已使用的节点编码（含分支块） */
export function collectCodes(steps: FlowStep[]): string[] {
  const codes: string[] = [];
  for (const step of steps) {
    codes.push(step.id);
    if (step.kind === 'branch') {
      for (const branch of step.branches) {
        codes.push(...collectCodes(branch.steps));
      }
    }
  }
  return codes;
}

export function walkApprovals(
  steps: FlowStep[],
  fn: (step: ApprovalStep) => void,
): void {
  for (const step of steps) {
    if (step.kind === 'approval') {
      fn(step);
      continue;
    }
    for (const branch of step.branches) walkApprovals(branch.steps, fn);
  }
}

/** 复制节点时重新生成节点/分支标识，避免编码冲突 */
export function regenerateStep(
  source: FlowStep,
  t: (key: string, args?: Record<string, unknown>) => string,
): FlowStep {
  const clone = JSON.parse(JSON.stringify(source)) as FlowStep;
  if (clone.kind === 'approval') {
    clone.id = newNodeCode();
    clone.name = t('pages.workflow.mimic.designer.duplicateSuffix', {
      name: clone.name || t('pages.workflow.mimic.nodeKinds.approval'),
    });
    delete clone.rejectTo;
    return clone;
  }
  clone.id = newNodeCode();
  clone.startCode = clone.id;
  clone.endCode = `gw_${clone.id}_end`;
  clone.branches = clone.branches.map((branch, index) => ({
    ...branch,
    id: `branch_${Math.random().toString(36).slice(2, 8)}`,
    name:
      branch.name ||
      t('pages.workflow.mimic.designer.branchName', {
        index: index + 1,
      }),
    steps: branch.steps.map((step) => regenerateStep(step, t)),
  }));
  return clone;
}

/**
 * 直接汇聚到结束节点的分支块只在整条链尾成立；链尾之后新增步骤时，
 * 把它改为经同类型汇聚网关继续流转，避免后续步骤无法接入。
 */
export function normalizeContinuation(
  steps: FlowStep[],
  endCode: string,
  atTail = true,
): void {
  steps.forEach((step, index) => {
    if (step.kind !== 'branch') return;
    const tail = atTail && index === steps.length - 1;
    if (!tail && branchEndCode(step) === endCode) {
      step.endCode = `gw_${step.id}_end`;
    }
    const branchesAtTail = tail && branchEndCode(step) === endCode;
    for (const branch of step.branches) {
      normalizeContinuation(branch.steps, endCode, branchesAtTail);
    }
  });
}

export function isDefaultBranch(branch?: Branch): boolean {
  return Boolean(
    branch && branch.condition !== undefined && !branch.condition.trim(),
  );
}
