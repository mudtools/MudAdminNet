import type { FlowIssue } from '../types.js';

import { describe, expect, it } from 'vitest';

import {
  firstBranchError,
  firstFieldError,
  groupIssues,
  issueFieldLabelKey,
  issueLocationLabel,
} from '../issues.js';

const issue = (patch: Partial<FlowIssue>): FlowIssue => ({
  level: 'error',
  message: '错误',
  ...patch,
});

describe('issues', () => {
  it('按定位对象分组并统计错误/提醒数', () => {
    const groups = groupIssues([
      issue({ message: 'A' }),
      issue({ message: 'B', stepId: 'n1' }),
      issue({ message: 'C', branchId: 'b1' }),
      issue({ message: 'D', level: 'warning', stepId: 'n2' }),
    ]);
    expect(groups.flow).toHaveLength(1);
    expect(groups.nodes).toHaveLength(2);
    expect(groups.conditions).toHaveLength(1);
    expect(groups.errorCount).toBe(3);
    expect(groups.warningCount).toBe(1);
  });

  it('取节点与分支字段的首条错误', () => {
    const issues = [
      issue({
        field: 'condition',
        message: '条件一',
        stepId: 'n1',
        branchId: 'b1',
      }),
      issue({
        field: 'condition',
        message: '条件二',
        stepId: 'n2',
        branchId: 'b2',
      }),
      issue({ field: 'name', message: '名称错', stepId: 'n1' }),
    ];
    expect(firstFieldError(issues, 'n1', 'condition')).toBe('条件一');
    expect(firstBranchError(issues, 'b2')).toBe('条件二');
    expect(
      firstBranchError(
        [
          issue({
            field: 'branch',
            message: '分支内还没有节点',
            branchId: 'b3',
          }),
        ],
        'b3',
      ),
    ).toBe('分支内还没有节点');
    expect(firstFieldError(issues, 'n9', 'condition')).toBe('');
  });

  it('位置文案按分支/节点/锚点区分', () => {
    expect(issueLocationLabel(issue({ branchId: 'b1' }))).toBe('条件');
    expect(issueLocationLabel(issue({ stepId: 'n1' }))).toBe('节点');
    expect(issueLocationLabel(issue({ anchor: 'release' }))).toBe('发布');
    expect(issueLocationLabel(issue({}))).toBe('流程');
  });

  it('技术字段名映射到业务文案键，未登记时返回 null', () => {
    expect(issueFieldLabelKey('formBinding')).toBe('formBinding');
    expect(issueFieldLabelKey('BusinessFormDescriptor')).toBe(
      'businessFormDescriptor',
    );
    expect(issueFieldLabelKey('unknownField')).toBeNull();
    expect(issueFieldLabelKey(undefined)).toBeNull();
  });
});
