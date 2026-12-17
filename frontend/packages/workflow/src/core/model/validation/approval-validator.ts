import type { ApprovalStep } from '../types.js';
import type { ValidationContext } from './context.js';

import { validateConditionDsl } from '../condition.js';
import { extText } from '../summary.js';

/** 子流程/会签/票签/超时动作等审批语义校验。 */
export function validateSubProcess(
  step: ApprovalStep,
  context: ValidationContext,
): void {
  const label = step.name || step.id;
  const code = extText(step.ext, 'SubProcessCode').trim();
  if (!code) {
    context.addError(`子流程节点「${label}」必须选择子流程`, {
      stepId: step.id,
      field: 'subProcessCode',
    });
  }
  const policy = (
    extText(step.ext, 'SubProcessVersionPolicy').trim() || 'latest'
  ).toLowerCase();
  if (policy !== 'latest' && policy !== 'fixed') {
    context.addError(
      `子流程节点「${label}」版本策略无效，仅支持 latest / fixed`,
      { stepId: step.id, field: 'subProcessVersion' },
    );
  } else if (
    policy === 'fixed' &&
    !extText(step.ext, 'SubProcessVersion').trim()
  ) {
    context.addError(`子流程节点「${label}」固定版本策略必须填写版本号`, {
      stepId: step.id,
      field: 'subProcessVersion',
    });
  }
  const inputError = mappingError(extText(step.ext, 'SubProcessInput'));
  if (inputError) {
    context.addError(
      `子流程节点「${label}」输入映射格式错误：${inputError}（应为 目标=来源）`,
      { stepId: step.id, field: 'subProcessInput' },
    );
  }
  const outputError = mappingError(extText(step.ext, 'SubProcessOutput'));
  if (outputError) {
    context.addError(
      `子流程节点「${label}」输出映射格式错误：${outputError}（应为 目标=来源）`,
      { stepId: step.id, field: 'subProcessOutput' },
    );
  }
}

export function timeoutActionError(step: ApprovalStep): null | string {
  if (!extText(step.ext, 'timeout').trim()) return null;
  const action = extText(step.ext, 'timeoutAction').trim() || 'autoPass';
  if (action === 'autoPass' || action === 'suspend') return null;
  if (action.startsWith('transferTo:')) {
    return action.slice('transferTo:'.length).trim()
      ? null
      : '超时转办目标不能为空';
  }
  return '超时处理策略非法';
}

export function validateVote(
  step: ApprovalStep,
  context: ValidationContext,
): void {
  if (step.collaborativeWay !== 'vote') return;
  const voteError = voteErrorOf(step);
  if (voteError) {
    context.addError(`审批节点「${step.name || step.id}」${voteError}`, {
      stepId: step.id,
      field: 'vote',
    });
  }
}

function voteErrorOf(step: ApprovalStep): null | string {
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

/** 驳回目标必须是前置节点且不能是自身。 */
export function validateRejectTarget(
  step: ApprovalStep,
  preceding: string[],
  context: ValidationContext,
): void {
  if (!step.rejectTo) return;
  if (step.rejectTo === step.id) {
    context.addError(`审批节点「${step.name || step.id}」不能驳回自身`, {
      stepId: step.id,
      field: 'rejectTo',
    });
  } else if (!preceding.includes(step.rejectTo)) {
    context.addError(
      `审批节点「${step.name || step.id}」的驳回目标不存在于前置节点`,
      { stepId: step.id, field: 'rejectTo' },
    );
  }
}

/** 与后端 ParseMapping 同口径：逗号/分号分隔，每段必须是 目标=来源 */
function mappingError(mapping: string): null | string {
  if (!mapping.trim()) return null;
  for (const pair of mapping.split(/[,;]/)) {
    const text = pair.trim();
    if (!text) continue;
    const index = text.indexOf('=');
    if (index <= 0 || index === text.length - 1) return text;
  }
  return null;
}
