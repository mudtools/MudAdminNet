import type {
  ApprovalStep,
  AutomationAction,
  FlowDocument,
  FlowStep,
} from './types';

/**
 * 版本结构对比（只读）：
 * - 流程属性、节点、分支条件三类差异；
 * - 节点按 nodeCode 对齐，分支按网关 + 序号对齐；
 * - 不做合并、不回写。
 */
export interface DiffEntry {
  after?: string;
  before?: string;
  label: string;
  type: 'added' | 'changed' | 'removed';
}

export interface NodeDiff {
  changes: DiffEntry[];
  id: string;
  name: string;
  status: 'added' | 'modified' | 'removed';
}

export interface VersionDiff {
  branches: DiffEntry[];
  flow: DiffEntry[];
  hasChanges: boolean;
  nodes: NodeDiff[];
}

export function diffDocuments(
  base: FlowDocument,
  target: FlowDocument,
): VersionDiff {
  const flow: DiffEntry[] = [];
  compareProperty(flow, '流程名称', base.flowName, target.flowName);
  compareProperty(flow, '分类', base.category ?? '', target.category ?? '');
  compareProperty(flow, '表单', formLabel(base), formLabel(target));
  compareProperty(
    flow,
    '流程监听器',
    listenerLabel(base.listenerType, base.listenerPath),
    listenerLabel(target.listenerType, target.listenerPath),
  );

  const baseSteps = flatten(base.steps);
  const targetSteps = flatten(target.steps);
  const nodes: NodeDiff[] = [];

  for (const [id, entry] of targetSteps) {
    const previous = baseSteps.get(id);
    if (!previous) {
      nodes.push({
        id,
        name: entry.step.name || id,
        status: 'added',
        changes: [{ type: 'added', label: '新增节点', after: entry.step.name }],
      });
      continue;
    }
    const changes = diffApproval(previous.step, entry.step);
    if (changes.length > 0) {
      nodes.push({
        id,
        name: entry.step.name || id,
        status: 'modified',
        changes,
      });
    }
  }
  for (const [id, entry] of baseSteps) {
    if (targetSteps.has(id)) continue;
    nodes.push({
      id,
      name: entry.step.name || id,
      status: 'removed',
      changes: [
        { type: 'removed', label: '删除节点', before: entry.step.name },
      ],
    });
  }

  const branches = diffBranches(base.steps, target.steps);
  return {
    flow,
    nodes,
    branches,
    hasChanges: flow.length + nodes.length + branches.length > 0,
  };
}

function diffApproval(before: ApprovalStep, after: ApprovalStep): DiffEntry[] {
  const changes: DiffEntry[] = [];
  compareProperty(changes, '名称', before.name, after.name);
  compareProperty(
    changes,
    '节点种类',
    before.nodeKind ?? 'approval',
    after.nodeKind ?? 'approval',
  );
  compareProperty(
    changes,
    '办理人',
    (before.permissionFlag ?? []).join('@@'),
    (after.permissionFlag ?? []).join('@@'),
  );
  compareProperty(
    changes,
    '协作方式',
    before.collaborativeWay,
    after.collaborativeWay,
  );
  compareProperty(changes, '票签', voteLabel(before), voteLabel(after));
  compareProperty(
    changes,
    '驳回目标',
    before.rejectTo ?? '',
    after.rejectTo ?? '',
  );
  compareProperty(changes, '表单', formLabel(before), formLabel(after));
  compareProperty(
    changes,
    '自动化动作',
    automationLabel(before.automation),
    automationLabel(after.automation),
  );
  return changes;
}

function diffBranches(before: FlowStep[], after: FlowStep[]): DiffEntry[] {
  const entries: DiffEntry[] = [];
  const beforeMap = flattenBranches(before);
  const afterMap = flattenBranches(after);
  for (const [key, entry] of afterMap) {
    const previous = beforeMap.get(key);
    if (!previous) {
      entries.push({
        type: 'added',
        label: '新增分支条件',
        after: entry.condition || '其他情况',
      });
      continue;
    }
    if ((previous.condition ?? '') !== (entry.condition ?? '')) {
      entries.push({
        type: 'changed',
        label: '分支条件变更',
        before: previous.condition || '其他情况',
        after: entry.condition || '其他情况',
      });
    }
  }
  for (const [key, entry] of beforeMap) {
    if (afterMap.has(key)) continue;
    entries.push({
      type: 'removed',
      label: '删除分支条件',
      before: entry.condition || '其他情况',
    });
  }
  return entries;
}

function flatten(
  steps: FlowStep[],
): Map<string, { path: string; step: ApprovalStep }> {
  const map = new Map<string, { path: string; step: ApprovalStep }>();
  const walk = (list: FlowStep[], path: string) => {
    for (const step of list) {
      if (step.kind === 'approval') {
        map.set(step.id, { path, step });
        continue;
      }
      for (const branch of step.branches) {
        walk(branch.steps, `${path}/${branch.name || '分支'}`);
      }
    }
  };
  walk(steps, '');
  return map;
}

function flattenBranches(
  steps: FlowStep[],
): Map<string, { condition?: string }> {
  const map = new Map<string, { condition?: string }>();
  const walk = (list: FlowStep[]) => {
    for (const step of list) {
      if (step.kind !== 'branch') continue;
      step.branches.forEach((branch, index) => {
        map.set(`${step.id}#${index}`, { condition: branch.condition });
        walk(branch.steps);
      });
    }
  };
  walk(steps);
  return map;
}

function compareProperty(
  target: DiffEntry[],
  label: string,
  before: string | undefined,
  after: string | undefined,
) {
  const left = before ?? '';
  const right = after ?? '';
  if (left === right) return;
  target.push({ type: 'changed', label, before: left, after: right });
}

function formLabel(document: {
  formCustom?: '' | 'N' | 'Y';
  formPath?: string;
}): string {
  if (document.formCustom === 'Y') {
    return document.formPath
      ? `在线表单：${document.formPath}`
      : '在线表单（未指定）';
  }
  if (document.formCustom === 'N') {
    return document.formPath || '业务表单（未指定路径）';
  }
  return '跟随流程表单';
}

function listenerLabel(type?: string, path?: string): string {
  return type || path ? `${type ?? ''}${path ? `：${path}` : ''}` : '无';
}

function voteLabel(step: ApprovalStep): string {
  return step.vote ? `${step.vote.type}:${step.vote.value}` : '无';
}

function automationLabel(actions?: AutomationAction[]): string {
  if (!actions || actions.length === 0) return '无';
  return `${actions.length} 个动作`;
}
