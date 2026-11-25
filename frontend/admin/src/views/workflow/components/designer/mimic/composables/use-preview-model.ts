import type { DefJson, NodeJson } from '@/api/workflow/designer/model';
import type { Flow } from '@/api/workflow/instance/model';

import type { FlowStep } from '../model/types';

export interface NodeRuntime {
  /** 0 未办理 / 1 待办理 / 2 已办理 */
  status: number;
  history: Flow[];
  promptContent?: NodeJson['promptContent'];
}

export interface PreviewRuntime {
  nodes: Map<string, NodeRuntime>;
}

/** 合并流程定义（结构/状态）与历史任务（办理人/意见） */
export function buildPreviewRuntime(
  def: DefJson | null,
  history: Flow[] = [],
): PreviewRuntime {
  const nodes = new Map<string, NodeRuntime>();
  for (const node of def?.nodeList ?? []) {
    const code = node.nodeCode;
    if (!code || node.nodeType !== 1) continue;
    nodes.set(code, {
      status: node.status ?? 0,
      history: history.filter((item) => item.nodeCode === code),
      promptContent: node.promptContent,
    });
  }
  return { nodes };
}

/** 分支状态：任一审批中 → 审批中；全部已完成 → 已完成；否则未开始 */
export function branchStatus(
  steps: FlowStep[],
  runtime: PreviewRuntime,
): number {
  const statuses = collectStatuses(steps, runtime);
  if (statuses.length === 0) return 0;
  if (statuses.some((status) => status === 1)) return 1;
  if (statuses.every((status) => status === 2)) return 2;
  return 0;
}

/** 统计全部执行节点（审批/抄送/办理/自动化/子流程），含所有分支，不含网关。 */
export function documentProgress(
  steps: FlowStep[],
  runtime: PreviewRuntime,
): { done: number; running: number; total: number } {
  const statuses = collectStatuses(steps, runtime);
  return {
    done: statuses.filter((status) => status === 2).length,
    running: statuses.filter((status) => status === 1).length,
    total: statuses.length,
  };
}

function collectStatuses(steps: FlowStep[], runtime: PreviewRuntime): number[] {
  const statuses: number[] = [];
  for (const step of steps) {
    if (step.kind === 'approval') {
      statuses.push(runtime.nodes.get(step.id)?.status ?? 0);
      continue;
    }
    for (const branch of step.branches) {
      statuses.push(...collectStatuses(branch.steps, runtime));
    }
  }
  return statuses;
}
