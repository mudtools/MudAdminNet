/**
 * 校验问题分组与字段级查询（问题抽屉、面板红框共用）。
 */
import type { FlowIssue } from './types.js';

export interface IssueGroups {
  /** 流程级问题（无节点/分支定位） */
  flow: FlowIssue[];
  /** 节点级问题 */
  nodes: FlowIssue[];
  /** 条件分支级问题 */
  conditions: FlowIssue[];
  errorCount: number;
  warningCount: number;
}

/** 按定位对象分组，保持校验产出顺序 */
export function groupIssues(issues: FlowIssue[]): IssueGroups {
  const groups: IssueGroups = {
    flow: [],
    nodes: [],
    conditions: [],
    errorCount: 0,
    warningCount: 0,
  };
  for (const issue of issues) {
    if (issue.level === 'error') groups.errorCount += 1;
    else if (issue.level === 'warning') groups.warningCount += 1;
    if (issue.branchId) groups.conditions.push(issue);
    else if (issue.stepId) groups.nodes.push(issue);
    else groups.flow.push(issue);
  }
  return groups;
}

/** 取某节点某字段的首条错误，供输入框红框/红字使用 */
export function firstFieldError(
  issues: FlowIssue[],
  stepId: string | undefined,
  field: string,
): string {
  const matched = issues.find(
    (issue) =>
      issue.level === 'error' &&
      issue.stepId === stepId &&
      issue.field === field,
  );
  return matched?.message ?? '';
}

/** 取某分支条件字段的首条错误 */
export function firstBranchError(
  issues: FlowIssue[],
  branchId: string,
): string {
  const matched = issues.find(
    (issue) =>
      issue.level === 'error' &&
      issue.branchId === branchId &&
      issue.field === 'condition',
  );
  return matched?.message ?? '';
}

/** 问题条目的位置文案 */
export function issueLocationLabel(issue: FlowIssue): string {
  if (issue.branchId) return '条件';
  if (issue.stepId) return '节点';
  if (issue.anchor === 'form') return '表单设计';
  if (issue.anchor === 'release') return '发布';
  if (issue.anchor === 'basic') return '基本信息';
  return '流程';
}

const ISSUE_FIELD_KEYS: Record<string, string> = {
  applicantName: 'applicantName',
  assignments: 'assignments',
  branch: 'branch',
  BusinessFormDescriptor: 'businessFormDescriptor',
  code: 'code',
  condition: 'condition',
  flowBinding: 'formBinding',
  flowCode: 'flowCode',
  flowName: 'flowName',
  formBinding: 'formBinding',
  name: 'name',
};

/**
 * 技术字段名到问题抽屉文案键的映射；未登记时返回 null，由调用方回退原值。
 * core 只负责映射关系，文案由各端 i18n 提供。
 */
export function issueFieldLabelKey(field: undefined | string): null | string {
  if (!field) return null;
  return ISSUE_FIELD_KEYS[field] ?? null;
}
