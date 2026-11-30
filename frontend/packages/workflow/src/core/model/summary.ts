/**
 * 节点摘要格式化（设计器卡片与预览共用）。
 */
import type {
  ApprovalStep,
  Branch,
  BranchStep,
  CollaborativeWay,
  GatewayKind,
  NodeKind,
  VoteRule,
} from './types.js';

import { DEPT_LEADER_FLAG } from './person.js';

const NODE_KIND_LABEL: Record<NodeKind, string> = {
  approval: '审批人',
  automation: '自动化',
  cc: '抄送人',
  recipient: '办理人',
  subProcess: '子流程',
};

/** 读取扩展属性文本：数组按逗号拼回，与 serializeExt 的落库形式一致 */
export function extText(
  ext: Record<string, unknown> | undefined,
  code: string,
): string {
  const raw = ext?.[code];
  if (Array.isArray(raw)) return raw.join(',');
  return raw === undefined || raw === null ? '' : String(raw);
}

/** 节点种类标题 */
export function nodeKindLabel(kind?: NodeKind): string {
  return NODE_KIND_LABEL[kind ?? 'approval'];
}

/** 非审批节点摘要：抄送/办理人显示人数，自动化显示动作数，子流程显示子流程编码 */
export function nodeKindSummary(step: ApprovalStep): string {
  const kind = step.nodeKind ?? 'approval';
  if (kind === 'automation') {
    return `${step.automation?.length ?? 0} 个动作`;
  }
  if (kind === 'subProcess') {
    const code = extText(step.ext, 'SubProcessCode').trim();
    return code ? `子流程 ${code}` : '未选择子流程';
  }
  const count = (step.permissionFlag ?? []).filter(Boolean).length;
  if (kind === 'cc') return count > 0 ? `抄送 ${count} 人` : '未配置抄送人';
  if (kind === 'recipient') {
    return count > 0 ? `办理人 ${count} 人` : '未配置办理人';
  }
  return count > 0 ? `${count} 人` : '未配置';
}

const WAY_LABEL: Record<CollaborativeWay, string> = {
  or: '或签',
  countersign: '会签',
  vote: '票签',
  sequence: '顺签',
};

const GATEWAY_LABEL: Record<GatewayKind, string> = {
  serial: '条件分支',
  parallel: '并行分支',
  inclusive: '包含分支',
};

export function collaborativeWayLabel(way: CollaborativeWay): string {
  return WAY_LABEL[way] ?? '或签';
}

export function gatewayLabel(gateway: GatewayKind): string {
  return GATEWAY_LABEL[gateway] ?? '条件分支';
}

/** 单个办理人标识的可读名称 */
export function permissionFlagLabel(
  flag: string,
  nameMap?: Record<string, string>,
): string {
  if (!flag) return '未设置';
  if (flag === '${initiator}' || flag === '$initiator') return '发起人';
  if (flag === DEPT_LEADER_FLAG) return '发起人部门负责人';
  if (flag === 'manager') return '直属上级';
  if (flag === 'deptLeader') return '部门负责人';
  if (flag.startsWith('level:dept:')) {
    return `部门逐级(${flag.slice('level:dept:'.length)})`;
  }
  if (flag.startsWith('level:manager:')) {
    return `汇报线逐级(${flag.slice('level:manager:'.length)})`;
  }
  if (flag.startsWith('formUser:')) {
    return `表单人员(${flag.slice('formUser:'.length)})`;
  }
  if (flag.startsWith('formDept:')) {
    return `表单部门(${flag.slice('formDept:'.length)})`;
  }
  const named = nameMap?.[flag];
  if (named) return named;
  if (flag.startsWith('role:')) return `角色(${flag.slice(5)})`;
  if (flag.startsWith('dept:')) return `部门(${flag.slice(5)})`;
  if (flag.startsWith('post:')) return `岗位(${flag.slice(5)})`;
  if (flag.startsWith('$') || flag.startsWith('#')) return '表达式';
  return flag;
}

/** 办理人摘要（最多展示 2 个） */
export function permissionSummary(
  flags: string[] | undefined,
  nameMap?: Record<string, string>,
): string {
  const list = (flags ?? []).filter(Boolean);
  if (list.length === 0) return '未设置审批人';
  const names = list.map((flag) => permissionFlagLabel(flag, nameMap));
  if (names.length <= 2) return names.join('、');
  return `${names.slice(0, 2).join('、')} 等`;
}

export function voteSummary(vote?: VoteRule): string {
  if (!vote) return '';
  switch (vote.type) {
    case 'expression': {
      return '表达式';
    }
    case 'passCount': {
      return `通过 ${vote.value || '-'} 人`;
    }
    case 'ratio': {
      return `通过率 ${vote.value || '-'}%`;
    }
    case 'rejectCount': {
      return `驳回 ${vote.value || '-'} 人`;
    }
    default: {
      return '';
    }
  }
}

/** 审批节点摘要：办理人 · 协作方式 · 人数 */
export function approvalStepSummary(
  step: ApprovalStep,
  nameMap?: Record<string, string>,
): string {
  const flags = (step.permissionFlag ?? []).filter(Boolean);
  if (flags.length === 0) return '未设置审批人';
  const parts = [
    permissionSummary(flags, nameMap),
    collaborativeWayLabel(step.collaborativeWay),
    `${flags.length} 人`,
  ];
  if (step.collaborativeWay === 'vote') {
    const vote = voteSummary(step.vote);
    if (vote) parts.push(vote);
  }
  return parts.join(' · ');
}

export function branchTypeLabel(step: BranchStep): string {
  if (step.decision) return step.name?.trim() || '规则集';
  return gatewayLabel(step.gateway);
}

/** 规则集规则标题：条件规则按序号，else 单独标注 */
export function decisionRuleLabel(branch: Branch, index: number): string {
  if (branch.condition !== undefined && !branch.condition.trim()) {
    return 'else 规则';
  }
  return `规则${index + 1}`;
}

export function branchSummary(branch: Branch): string {
  if (!branch.condition) return '其他情况';
  return branch.condition;
}
