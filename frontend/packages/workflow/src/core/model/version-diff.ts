import type { WorkflowFormBinding } from '@mud/contracts/workflow';

import type { ApprovalStep, FlowDocument, FlowStep } from './types.js';

/**
 * 版本结构对比（只读）：
 * - 节点按 nodeCode 对齐，分支按网关 + 序号对齐；
 * - 扩展配置先按 JSON 语义归一，再按对象键排序比较，数组保持顺序；
 * - 不合并、不回写。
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

const NODE_EVENT_FIELDS = [
  'attachedToNodeCode',
  'eventName',
  'eventType',
  'interrupting',
] as const;

export function diffDocuments(
  base: FlowDocument,
  target: FlowDocument,
): VersionDiff {
  const flow: DiffEntry[] = [];
  compareProperty(flow, '流程名称', base.flowName, target.flowName);
  compareProperty(flow, '分类', base.category ?? '', target.category ?? '');
  compareProperty(
    flow,
    '表单',
    formLabel(base.formBinding),
    formLabel(target.formBinding),
  );
  compareProperty(
    flow,
    '发起人表单',
    formLabel(base.applicant.formBinding, true),
    formLabel(target.applicant.formBinding, true),
  );
  compareProperty(
    flow,
    '表单设计',
    stableValue(base.formDesign),
    stableValue(target.formDesign),
  );
  compareProperty(
    flow,
    '业务表单描述符',
    stableValue(base.startExt?.BusinessFormDescriptor),
    stableValue(target.startExt?.BusinessFormDescriptor),
  );
  compareProperty(
    flow,
    '流程监听器',
    listenerLabel(base.listenerType, base.listenerPath),
    listenerLabel(target.listenerType, target.listenerPath),
  );
  compareProperty(
    flow,
    '流程扩展属性',
    stableValue(base.ext),
    stableValue(target.ext),
  );
  compareProperty(
    flow,
    '发起人名称',
    base.applicant.name,
    target.applicant.name,
  );
  compareProperty(
    flow,
    '发起人权限',
    stableValue(base.applicant.permissionFlag),
    stableValue(target.applicant.permissionFlag),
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
    stableValue(before.permissionFlag),
    stableValue(after.permissionFlag),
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
  compareProperty(
    changes,
    '表单',
    formLabel(before.formBinding, true),
    formLabel(after.formBinding, true),
  );
  compareProperty(
    changes,
    '节点监听器',
    listenerLabel(before.listenerType, before.listenerPath),
    listenerLabel(after.listenerType, after.listenerPath),
  );
  compareProperty(
    changes,
    '自动化动作',
    automationLabel(before),
    automationLabel(after),
  );
  compareProperty(
    changes,
    '字段权限',
    stableValue(before.ext?.FormFieldPermissionEnum),
    stableValue(after.ext?.FormFieldPermissionEnum),
  );
  for (const field of NODE_EVENT_FIELDS) {
    compareProperty(
      changes,
      `节点事件：${field}`,
      eventValue(before, field),
      eventValue(after, field),
    );
  }
  diffExt(changes, before.ext, after.ext);
  return changes;
}

function diffExt(
  changes: DiffEntry[],
  before?: Record<string, unknown>,
  after?: Record<string, unknown>,
): void {
  const left = before ?? {};
  const right = after ?? {};
  const codes = [
    ...new Set([...Object.keys(left), ...Object.keys(right)]),
  ].sort();
  for (const code of codes) {
    // 自动化与字段权限已有独立语义条目，避免重复展示。
    if (code === 'AutomationEnum' || code === 'FormFieldPermissionEnum')
      continue;
    compareProperty(
      changes,
      `扩展属性：${code}`,
      stableValue(left[code]),
      stableValue(right[code]),
    );
  }
}

function diffBranches(before: FlowStep[], after: FlowStep[]): DiffEntry[] {
  const entries: DiffEntry[] = [];
  const beforeMap = flattenBranches(before);
  const afterMap = flattenBranches(after);
  for (const [key, entry] of afterMap) {
    const previous = beforeMap.get(key);
    const label = branchLabel(entry);
    if (!previous) {
      entries.push({
        type: 'added',
        label: '新增分支条件',
        after: entry.condition || '其他情况',
      });
      continue;
    }
    compareProperty(
      entries,
      '分支块名称变更',
      previous.blockName || previous.id,
      entry.blockName || entry.id,
    );
    compareProperty(entries, '网关类型变更', previous.gateway, entry.gateway);
    compareProperty(
      entries,
      '分支类型变更',
      previous.decision ? '规则集' : '条件分支',
      entry.decision ? '规则集' : '条件分支',
    );
    compareProperty(
      entries,
      `分支名称变更（${label}）`,
      previous.name,
      entry.name,
    );
    if ((previous.condition ?? '') !== (entry.condition ?? '')) {
      entries.push({
        type: 'changed',
        label: '分支条件变更',
        before: previous.condition || '其他情况',
        after: entry.condition || '其他情况',
      });
    }
    compareProperty(
      entries,
      `规则赋值变更（${label}）`,
      stableValue(previous.assignments),
      stableValue(entry.assignments),
    );
    compareProperty(
      entries,
      `分支起始编码变更（${label}）`,
      previous.startCode,
      entry.startCode,
    );
    compareProperty(
      entries,
      `分支汇聚编码变更（${label}）`,
      previous.endCode,
      entry.endCode,
    );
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

interface BranchDiffEntry {
  assignments?: unknown;
  blockName?: string;
  condition?: string;
  decision?: boolean;
  endCode?: string;
  gateway: string;
  id: string;
  name: string;
  startCode?: string;
}

function flattenBranches(steps: FlowStep[]): Map<string, BranchDiffEntry> {
  const map = new Map<string, BranchDiffEntry>();
  const walk = (list: FlowStep[]) => {
    for (const step of list) {
      if (step.kind !== 'branch') continue;
      step.branches.forEach((branch, index) => {
        map.set(`${step.id}#${index}`, {
          assignments: branch.assignments,
          blockName: step.name,
          condition: branch.condition,
          decision: step.decision,
          endCode: step.endCode,
          gateway: step.gateway,
          id: step.id,
          name: branch.name,
          startCode: step.startCode,
        });
        walk(branch.steps);
      });
    }
  };
  walk(steps);
  return map;
}

function branchLabel(entry: BranchDiffEntry): string {
  return `${entry.blockName || entry.id}#${entry.name}`;
}

function compareProperty(
  target: DiffEntry[],
  label: string,
  before: string | undefined,
  after: string | undefined,
): void {
  const left = before ?? '';
  const right = after ?? '';
  if (left === right) return;
  target.push({ type: 'changed', label, before: left, after: right });
}

/** JSON 字符串按语义比较；普通字符串保留原文，对象键稳定排序。 */
function stableValue(value: unknown): string {
  if (value === undefined || value === null) return '';
  if (typeof value === 'string') {
    const text = value.trim();
    if (
      text &&
      ((text.startsWith('{') && text.endsWith('}')) ||
        (text.startsWith('[') && text.endsWith(']')))
    ) {
      try {
        return JSON.stringify(sortSemantic(JSON.parse(text)));
      } catch {
        // 损坏原文仍参与比较，不能被静默忽略。
      }
    }
    return value;
  }
  return JSON.stringify(sortSemantic(value));
}

function sortSemantic(value: unknown): unknown {
  if (Array.isArray(value)) return value.map(sortSemantic);
  if (value && typeof value === 'object') {
    return Object.fromEntries(
      Object.entries(value)
        .sort(([left], [right]) => left.localeCompare(right))
        .map(([key, item]) => [key, sortSemantic(item)]),
    );
  }
  return value;
}

function formLabel(
  binding: null | undefined | WorkflowFormBinding,
  followable = false,
): string {
  if (binding === undefined) return followable ? '跟随流程表单' : '无表单';
  if (binding === null || binding.kind === 'NONE') return '无表单';
  if (binding.kind === 'BUSINESS') {
    return binding.route
      ? `业务表单：${binding.route}`
      : '业务表单（未指定路由）';
  }
  return binding.formId && binding.formVersionId
    ? `在线表单：${binding.formId} / ${binding.formVersionId}`
    : '在线表单（未指定精确版本）';
}

function listenerLabel(type?: string, path?: string): string {
  return type || path ? `${type ?? ''}${path ? `：${path}` : ''}` : '无';
}

function eventValue(
  step: ApprovalStep,
  field: (typeof NODE_EVENT_FIELDS)[number],
): string | undefined {
  const value = step.event?.[field];
  return value === undefined ? undefined : String(value);
}

function voteLabel(step: ApprovalStep): string {
  return step.vote ? `${step.vote.type}:${step.vote.value}` : '无';
}

function automationLabel(step: ApprovalStep): string {
  if (step.automation !== undefined) {
    return step.automation.length > 0 ? stableValue(step.automation) : '无';
  }
  // 损坏的 AutomationEnum 无法安全编辑，但仍必须显示原文差异。
  return stableValue(step.ext?.AutomationEnum) || '无';
}
