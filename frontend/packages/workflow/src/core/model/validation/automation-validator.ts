import type { ApprovalStep } from '../types.js';
import type { ValidationContext } from './context.js';

/** 自动化节点动作校验：HTTP 绝对地址、变量 key、消息内容。 */
export function validateAutomationStep(
  step: ApprovalStep,
  context: ValidationContext,
): void {
  const actions = step.automation ?? [];
  if (actions.length === 0) {
    // 损坏原文尚未编辑时允许原样保存，由 NodeKindPanel 展示诊断，避免打开保存一次丢配置。
    if (
      step.automation === undefined &&
      step.ext?.AutomationEnum !== undefined
    ) {
      return;
    }
    context.addError(
      `自动化节点「${step.name || step.id}」至少需要配置一个动作`,
      { stepId: step.id, field: 'automation' },
    );
    return;
  }
  actions.forEach((action, actionIndex) => {
    if (
      action.type === 'http' &&
      !action.connectorCode?.trim() &&
      !isAbsoluteHttpUrl(action.url)
    ) {
      context.addError(
        `自动化节点「${step.name || step.id}」第 ${actionIndex + 1} 个 HTTP 动作必须使用 HTTP(S) 绝对地址，或选择连接器`,
        { stepId: step.id, field: 'automation' },
      );
    }
    if (action.type === 'variable' && !(action.key ?? '').trim()) {
      context.addError(
        `自动化节点「${step.name || step.id}」第 ${actionIndex + 1} 个变量动作缺少 key`,
        { stepId: step.id, field: 'automation' },
      );
    }
    if (action.type === 'message' && !(action.content ?? '').trim()) {
      context.addError(
        `自动化节点「${step.name || step.id}」第 ${actionIndex + 1} 个消息动作缺少内容`,
        { stepId: step.id, field: 'automation' },
      );
    }
  });
}

function isAbsoluteHttpUrl(raw?: string): boolean {
  const text = raw?.trim();
  if (!text) return false;
  try {
    const url = new URL(text);
    return (
      (url.protocol === 'http:' || url.protocol === 'https:') &&
      Boolean(url.hostname)
    );
  } catch {
    return false;
  }
}
