import type {
  ApprovalStep,
  BranchStep,
  FlowDocument,
  FlowIssue,
  FlowStep,
} from './types';

/**
 * 前端结构与业务规则校验（与后端 FlowDefinitionRules 对齐）。
 */
import { validateConditionDsl } from './condition';
import { branchEndCode, branchStartCode } from './layout';

export function validateDocument(document: FlowDocument): FlowIssue[] {
  const issues: FlowIssue[] = [];
  if (!document.flowName.trim()) {
    issues.push({
      level: 'error',
      message: '流程名称不能为空',
      field: 'flowName',
    });
  }
  if (!document.flowCode.trim()) {
    issues.push({
      level: 'error',
      message: '流程编码不能为空',
      field: 'flowCode',
    });
  }
  if (document.formCustom === 'Y') {
    if (!document.formPath) {
      issues.push({
        level: 'error',
        message: '在线表单必须选择已发布的表单',
        field: 'formPath',
      });
    } else if (!/^\d+$/.test(document.formPath)) {
      issues.push({
        level: 'error',
        message: '在线表单必须选择表单库中的表单，不能填写业务路由',
        field: 'formPath',
      });
    }
  }
  if (!document.applicant.name.trim()) {
    issues.push({
      level: 'error',
      message: '发起人名称不能为空',
      field: 'applicantName',
    });
  }

  const usedCodes = new Set<string>([
    document.applicant.id,
    document.endCode || 'end',
    document.startCode || 'start',
  ]);
  if (!document.applicant.id) {
    issues.push({ level: 'error', message: '发起人节点编码不能为空' });
  }

  let approvalCount = 0;
  walk(document.steps, {
    depth: 0,
    preceding: [document.applicant.id],
    usedCodes,
  });

  if (approvalCount === 0) {
    issues.push({ level: 'warning', message: '流程尚未配置审批节点' });
  }

  return issues;

  function walk(
    steps: FlowStep[],
    context: { depth: number; preceding: string[]; usedCodes: Set<string> },
  ): void {
    if (context.depth > 2) {
      issues.push({
        level: 'warning',
        message: `分支嵌套超过 2 层（第 ${context.depth} 层），建议拆分流程`,
      });
    }

    steps.forEach((step, index) => {
      if (step.kind === 'approval') {
        if (!step.nodeKind || step.nodeKind === 'approval') approvalCount += 1;
        validateApproval(step, context, index);
        return;
      }
      validateBranch(step, context, index, steps.length);
    });
  }

  function validateApproval(
    step: ApprovalStep,
    context: { depth: number; preceding: string[]; usedCodes: Set<string> },
    index: number,
  ): void {
    if (!step.id) {
      issues.push({ level: 'error', message: '审批节点编码不能为空' });
    } else if (context.usedCodes.has(step.id)) {
      issues.push({
        level: 'error',
        message: `节点编码重复：${step.id}`,
        stepId: step.id,
        field: 'code',
      });
    } else {
      context.usedCodes.add(step.id);
    }

    if (!step.name.trim()) {
      issues.push({
        level: 'error',
        message: `第 ${index + 1} 个审批节点名称不能为空`,
        stepId: step.id,
        field: 'name',
      });
    }
    if (step.formCustom === 'Y' && !/^\d+$/.test(step.formPath ?? '')) {
      issues.push({
        level: 'error',
        message: `节点「${step.name || step.id}」选择在线表单时必须指定表单库中的表单`,
        stepId: step.id,
        field: 'formPath',
      });
    }
    if (step.formCustom === 'N' && !step.formPath?.trim()) {
      issues.push({
        level: 'warning',
        message: `节点「${step.name || step.id}」未填写业务表单路径`,
        stepId: step.id,
        field: 'formPath',
      });
    }
    if (!(step.permissionFlag ?? []).some(Boolean)) {
      const label = nodeKindLabel(step);
      issues.push({
        level: 'error',
        message: `${label}「${step.name || step.id}」未配置${
          step.nodeKind === 'cc' ? '抄送人' : '办理人'
        }`,
        stepId: step.id,
        field: 'permissionFlag',
      });
    }
    if (nodeKindOf(step) === 'automation') {
      validateAutomation(step, issues);
    }
    if (nodeKindOf(step) !== 'approval') {
      return;
    }
    if (step.collaborativeWay === 'vote') {
      const voteError = validateVote(step);
      if (voteError) {
        issues.push({
          level: 'error',
          message: `审批节点「${step.name || step.id}」${voteError}`,
          stepId: step.id,
          field: 'vote',
        });
      }
    }
    if (step.rejectTo) {
      if (step.rejectTo === step.id) {
        issues.push({
          level: 'error',
          message: `审批节点「${step.name || step.id}」不能驳回自身`,
          stepId: step.id,
          field: 'rejectTo',
        });
      } else if (!context.preceding.includes(step.rejectTo)) {
        issues.push({
          level: 'error',
          message: `审批节点「${step.name || step.id}」的驳回目标不存在于前置节点`,
          stepId: step.id,
          field: 'rejectTo',
        });
      }
    }
    context.preceding.push(step.id);
  }

  function validateBranch(
    step: BranchStep,
    context: { depth: number; preceding: string[]; usedCodes: Set<string> },
    index: number,
    length: number,
  ): void {
    if (!step.id) {
      issues.push({ level: 'error', message: '分支节点编码不能为空' });
    }
    if (step.gateway !== 'serial' && context.depth > 0) {
      issues.push({
        level: 'error',
        message: `${step.gateway === 'parallel' ? '并行' : '包含'}分支不能嵌套在其它分支内，否则无法汇聚到结束节点`,
        stepId: step.id,
      });
    }
    // 网关开始/结束本身也是节点，参与编码唯一性校验；
    // 并行/包含分支以及汇聚到全局结束的串行分支不会生成结束网关。
    const mergedToEnd =
      step.gateway !== 'serial' || branchEndCode(step) === document.endCode;
    const gatewayCodes = [branchStartCode(step)];
    if (!mergedToEnd) gatewayCodes.push(branchEndCode(step));
    for (const code of gatewayCodes) {
      if (context.usedCodes.has(code)) {
        issues.push({
          level: 'error',
          message: `节点编码重复：${code}`,
          stepId: step.id,
        });
      } else {
        context.usedCodes.add(code);
      }
    }
    if (step.branches.length < 2) {
      issues.push({
        level: 'error',
        message: '分支至少需要 2 条',
        stepId: step.id,
        field: 'branch',
      });
    }
    if (mergedToEnd && index < length - 1) {
      issues.push({
        level: 'error',
        message: '该分支直接汇聚到结束节点，其后不能再插入步骤',
        stepId: step.id,
        field: 'branch',
      });
    }
    if (
      step.gateway === 'serial' &&
      !step.branches.some((branch) => !(branch.condition ?? '').trim())
    ) {
      issues.push({
        level: 'warning',
        message: '条件分支未设置默认条件（其他情况）',
        stepId: step.id,
        field: 'branch',
      });
    }

    const conditions = new Set<string>();
    step.branches.forEach((branch, branchIndex) => {
      if (branch.steps.length === 0) {
        issues.push({
          level: 'error',
          message: `第 ${branchIndex + 1} 条分支不能为空`,
          stepId: step.id,
          branchId: branch.id,
          field: 'branch',
        });
      }
      const conditionError = validateConditionDsl(branch.condition);
      if (conditionError) {
        issues.push({
          level: 'error',
          message: `第 ${branchIndex + 1} 条分支条件错误：${conditionError}`,
          stepId: step.id,
          branchId: branch.id,
          field: 'condition',
        });
      }
      const conditionKey = (branch.condition ?? '').trim();
      if (conditionKey) {
        if (conditions.has(conditionKey)) {
          issues.push({
            level: 'warning',
            message: `第 ${branchIndex + 1} 条分支条件重复：${conditionKey}`,
            stepId: step.id,
            branchId: branch.id,
            field: 'condition',
          });
        }
        conditions.add(conditionKey);
      }
      walk(branch.steps, {
        depth: context.depth + 1,
        preceding: [...context.preceding],
        usedCodes: context.usedCodes,
      });
    });
  }
}

function nodeKindOf(
  step: ApprovalStep,
): 'approval' | 'automation' | 'cc' | 'recipient' {
  return step.nodeKind ?? 'approval';
}

function nodeKindLabel(step: ApprovalStep): string {
  switch (nodeKindOf(step)) {
    case 'automation': {
      return '自动化节点';
    }
    case 'cc': {
      return '抄送节点';
    }
    case 'recipient': {
      return '办理节点';
    }
    default: {
      return '审批节点';
    }
  }
}

function validateAutomation(step: ApprovalStep, issues: FlowIssue[]): void {
  const actions = step.automation ?? [];
  if (actions.length === 0) {
    issues.push({
      level: 'error',
      message: `自动化节点「${step.name || step.id}」至少需要配置一个动作`,
      stepId: step.id,
      field: 'automation',
    });
    return;
  }
  actions.forEach((action, actionIndex) => {
    if (action.type === 'http' && !/^https?:\/\/.+/i.test(action.url ?? '')) {
      issues.push({
        level: 'error',
        message: `自动化节点「${step.name || step.id}」第 ${actionIndex + 1} 个 HTTP 动作地址不合法`,
        stepId: step.id,
        field: 'automation',
      });
    }
    if (action.type === 'variable' && !(action.key ?? '').trim()) {
      issues.push({
        level: 'error',
        message: `自动化节点「${step.name || step.id}」第 ${actionIndex + 1} 个变量动作缺少 key`,
        stepId: step.id,
        field: 'automation',
      });
    }
    if (action.type === 'message' && !(action.content ?? '').trim()) {
      issues.push({
        level: 'error',
        message: `自动化节点「${step.name || step.id}」第 ${actionIndex + 1} 个消息动作缺少内容`,
        stepId: step.id,
        field: 'automation',
      });
    }
  });
}

function validateVote(step: ApprovalStep): null | string {
  const vote = step.vote;
  if (!vote) return '票签必须配置票签策略';
  const value = (vote.value ?? '').trim();
  switch (vote.type) {
    case 'expression': {
      return validateConditionDsl(value);
    }
    case 'passCount':
    case 'rejectCount': {
      return /^[1-9]\d*$/.test(value) ? null : '票签固定人数必须是正整数';
    }
    case 'ratio': {
      const num = Number(value);
      if (!value || Number.isNaN(num)) return '票签通过率必须是数字';
      if (num < 0.001 || num > 100) return '票签通过率必须在 0.001-100 之间';
      if (!/^\d+(\.\d{1,3})?$/.test(value)) return '票签通过率最多保留三位小数';
      return null;
    }
    default: {
      return null;
    }
  }
}
