import type { ApprovalStep, BranchStep, FlowStep } from '../types.js';
import type { ValidationContext } from './context.js';

import {
  FIELD_PERMISSION_EXT_CODE,
  parseFieldPermissions,
} from '../field-permission.js';
import { branchEndCode, branchStartCode } from '../layout.js';
import {
  timeoutActionError,
  validateRejectTarget,
  validateSubProcess,
  validateVote,
} from './approval-validator.js';
import { validateAutomationStep } from './automation-validator.js';
import { validateBranchRule, validateDecision } from './decision-validator.js';
import { validateBindingConsistency } from './definition-validator.js';

/** 一次遍历中的路径状态：嵌套深度与前置节点链（分支各自复制一份）。 */
interface WalkState {
  depth: number;
  preceding: string[];
}

/** 节点遍历、结构基础校验与各阶段校验器的编排。 */
export function validateNodes(context: ValidationContext): void {
  const { document } = context;
  if (!document.applicant.id) {
    context.addError('发起人节点编码不能为空');
  }
  context.usedCodes.add(document.applicant.id);
  context.usedCodes.add(document.endCode || 'end');
  context.usedCodes.add(document.startCode || 'start');

  walk(document.steps, { depth: 0, preceding: [document.applicant.id] });

  if (context.approvalCount === 0) {
    context.addWarning('流程尚未配置审批节点');
  }

  function walk(steps: FlowStep[], state: WalkState): void {
    if (state.depth > 2) {
      context.addWarning(
        `分支嵌套超过 2 层（第 ${state.depth} 层），建议拆分流程`,
      );
    }

    steps.forEach((step, index) => {
      if (step.kind === 'approval') {
        if (!step.nodeKind || step.nodeKind === 'approval') {
          context.approvalCount += 1;
        }
        validateApproval(step, state, index);
        return;
      }
      validateBranch(step, state, index, steps.length);
    });
  }

  function validateApproval(
    step: ApprovalStep,
    state: WalkState,
    index: number,
  ): void {
    if (!step.id) {
      context.addError('审批节点编码不能为空');
    } else if (context.usedCodes.has(step.id)) {
      context.addError(`节点编码重复：${step.id}`, {
        stepId: step.id,
        field: 'code',
      });
    } else {
      context.usedCodes.add(step.id);
    }

    if (!step.name.trim()) {
      context.addError(`第 ${index + 1} 个审批节点名称不能为空`, {
        stepId: step.id,
        field: 'name',
      });
    }
    // 子流程节点不挂办理人/表单：配置项全部在 node.ext，独占一套规则。
    // 它不产生待办、不能作为驳回目标（后端退回白名单同样只放行审批/办理节点），
    // 因此不进入前置可选集合，避免设计期放行、运行期才拒绝。
    if (nodeKindOf(step) === 'subProcess') {
      validateSubProcess(step, context);
      return;
    }
    validateBindingConsistency(
      step.formBinding,
      document.formBinding,
      `节点「${step.name || step.id}」`,
      context,
      'formBinding',
      step.id,
    );
    validateNodeFieldPermissions(step, context);
    const timeoutError = timeoutActionError(step);
    if (timeoutError) {
      context.addError(`节点「${step.name || step.id}」${timeoutError}`, {
        stepId: step.id,
        field: 'timeoutAction',
      });
    }
    if (
      nodeKindOf(step) !== 'automation' &&
      !(step.permissionFlag ?? []).some(Boolean)
    ) {
      const label = nodeKindLabel(step);
      context.addError(
        `${label}「${step.name || step.id}」未配置${
          step.nodeKind === 'cc' ? '抄送人' : '办理人'
        }`,
        { stepId: step.id, field: 'permissionFlag' },
      );
    }
    if (nodeKindOf(step) === 'automation') {
      validateAutomationStep(step, context);
    }
    if (nodeKindOf(step) !== 'approval') {
      return;
    }
    validateVote(step, context);
    validateRejectTarget(step, state.preceding, context);
    state.preceding.push(step.id);
  }

  function validateBranch(
    step: BranchStep,
    state: WalkState,
    index: number,
    length: number,
  ): void {
    if (!step.id) {
      context.addError('分支节点编码不能为空');
    }
    // 网关开始/结束本身也是节点，参与编码唯一性校验；
    // 直接汇聚到流程结束节点的分支块不会生成结束网关。
    const mergedToEnd = branchEndCode(step) === (document.endCode || 'end');
    const gatewayCodes = [branchStartCode(step)];
    if (!mergedToEnd) gatewayCodes.push(branchEndCode(step));
    for (const code of gatewayCodes) {
      if (context.usedCodes.has(code)) {
        context.addError(`节点编码重复：${code}`, { stepId: step.id });
      } else {
        context.usedCodes.add(code);
      }
    }
    if (step.branches.length < 2) {
      context.addError(
        step.decision
          ? '规则集至少需要一条条件规则与一条 else 规则'
          : '分支至少需要 2 条',
        { stepId: step.id, field: 'branch' },
      );
    }
    if (step.decision) {
      validateDecision(step, context);
    }
    if (mergedToEnd && index < length - 1) {
      context.addError('该分支直接汇聚到结束节点，其后不能再插入步骤', {
        stepId: step.id,
        field: 'branch',
      });
    }
    if (step.gateway === 'serial' && !step.decision) {
      const defaultCount = step.branches.filter(
        (branch) => !(branch.condition ?? '').trim(),
      ).length;
      // 运行期只把首条空条件出线当兜底，缺失/重复都会在发布门禁抛错，
      // 因此这里标记 blocking：设计器前置提示并在发布前拦截，避免用户白跑一趟。
      if (defaultCount === 0) {
        context.addWarning('条件分支未设置默认条件（其他情况），发布将被阻断', {
          stepId: step.id,
          field: 'branch',
          blocking: true,
        });
      } else if (defaultCount > 1) {
        context.addWarning(
          `条件分支存在 ${defaultCount} 条默认条件（其他情况），只允许保留一条，发布将被阻断`,
          { stepId: step.id, field: 'branch', blocking: true },
        );
      }
    }

    const conditions = new Set<string>();
    step.branches.forEach((branch, branchIndex) => {
      validateBranchRule(step, branch, branchIndex, conditions, context);
      walk(branch.steps, {
        depth: state.depth + 1,
        preceding: [...state.preceding],
      });
    });
  }
}

function nodeKindOf(
  step: ApprovalStep,
): 'approval' | 'automation' | 'cc' | 'recipient' | 'subProcess' {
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

function validateNodeFieldPermissions(
  step: ApprovalStep,
  context: ValidationContext,
): void {
  const { descriptorsByPath, hasFieldCatalog } = context;
  if (!hasFieldCatalog || step.ext?.[FIELD_PERMISSION_EXT_CODE] === undefined) {
    return;
  }
  for (const row of parseFieldPermissions(
    step.ext[FIELD_PERMISSION_EXT_CODE],
  )) {
    const descriptor = descriptorsByPath.get(row.field);
    if (!descriptor) {
      context.addError(
        `节点「${step.name || step.id}」字段权限目标不存在：${row.field}`,
        { stepId: step.id, field: FIELD_PERMISSION_EXT_CODE },
      );
    } else if (!descriptor.permissionable) {
      context.addError(
        `节点「${step.name || step.id}」字段不支持权限配置：${row.field}`,
        { stepId: step.id, field: FIELD_PERMISSION_EXT_CODE },
      );
    }
  }
}
