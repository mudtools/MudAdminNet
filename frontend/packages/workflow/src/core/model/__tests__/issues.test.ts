import type { FlowIssue } from '../types.js';

import { describe, expect, it } from 'vitest';

import { firstBranchError, firstFieldError, groupIssues } from '../issues.js';

const issues: FlowIssue[] = [
  { level: 'error', message: '流程名称不能为空', field: 'flowName' },
  { level: 'warning', message: '流程尚未配置审批节点' },
  {
    level: 'error',
    message: '审批节点未配置办理人',
    stepId: 'a',
    field: 'permissionFlag',
  },
  {
    level: 'error',
    message: '分支条件错误',
    stepId: 'b',
    branchId: 'branch_1',
    field: 'condition',
  },
];

describe('groupIssues', () => {
  it('按流程/节点/条件分组并统计级别', () => {
    const groups = groupIssues(issues);
    expect(groups.flow).toHaveLength(2);
    expect(groups.nodes).toHaveLength(1);
    expect(groups.conditions).toHaveLength(1);
    expect(groups.errorCount).toBe(3);
    expect(groups.warningCount).toBe(1);
  });

  it('字段级与分支级错误查询只命中 error', () => {
    expect(firstFieldError(issues, 'a', 'permissionFlag')).toBe(
      '审批节点未配置办理人',
    );
    expect(firstFieldError(issues, 'a', 'name')).toBe('');
    expect(firstBranchError(issues, 'branch_1')).toBe('分支条件错误');
  });
});
