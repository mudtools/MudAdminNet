import type { WorkflowFormBinding } from '@mud/contracts/workflow';

import type { ValidationContext } from './context.js';

import {
  validateBusinessFormDescriptor,
  validateFormBinding,
} from '../../form-binding.js';

/** 流程名称/编码、表单绑定与业务描述符的定义级校验。 */
export function validateDefinition(context: ValidationContext): void {
  const { document, options } = context;
  if (!document.flowName.trim()) {
    context.addError('流程名称不能为空', { field: 'flowName' });
  }
  if (!document.flowCode.trim()) {
    context.addError('流程编码不能为空', { field: 'flowCode' });
  }
  const bindingError = validateFormBinding(document.formBinding);
  if (bindingError) {
    context.addError(`定义级表单绑定错误：${bindingError}`, {
      field: 'formBinding',
    });
  }
  validateBindingConsistency(
    document.applicant.formBinding,
    document.formBinding,
    `发起人节点「${document.applicant.name || document.applicant.id}」`,
    context,
    'applicant.formBinding',
  );
  // 缺描述符是「配置未完成」而非数据非法：blocking warning，保存时软拦截并给出路引导。
  if (
    document.formBinding?.kind === 'BUSINESS' &&
    document.startExt?.BusinessFormDescriptor === undefined
  ) {
    context.addWarning('业务表单尚未配置字段描述符，点击保存可查看引导', {
      field: 'formBinding',
      anchor: 'form',
      action: 'goto-business-descriptor',
      blocking: true,
    });
  }
  const rawDescriptor = document.startExt?.BusinessFormDescriptor;
  const descriptorError =
    rawDescriptor === undefined
      ? null
      : validateBusinessFormDescriptor(
          rawDescriptor,
          document.formBinding?.kind === 'BUSINESS'
            ? document.formBinding.route
            : undefined,
        );
  if (descriptorError) {
    context.addError(`开始节点业务表单描述符错误：${descriptorError}`, {
      field: 'BusinessFormDescriptor',
    });
  } else if (
    rawDescriptor !== undefined &&
    document.formBinding?.kind === 'BUSINESS'
  ) {
    const fields = (rawDescriptor as { fields?: unknown }).fields;
    if (Array.isArray(fields) && fields.length === 0) {
      context.addWarning('业务表单描述符尚未声明任何字段', {
        field: 'BusinessFormDescriptor',
        anchor: 'form',
      });
    }
  }
  // route 未登记不阻断保存/发布，只提示运行时无法进入（FR-3.4）。
  if (
    document.formBinding?.kind === 'BUSINESS' &&
    options.routeRegistered === false
  ) {
    context.addWarning(
      `业务路由 ${document.formBinding.route} 未在共享清单登记，运行时将无法进入，需业务端先完成注册`,
      { field: 'formBinding', anchor: 'basic' },
    );
  }
  if (!document.applicant.name.trim()) {
    context.addError('发起人名称不能为空', { field: 'applicantName' });
  }
}

/** 节点 undefined 表示跟随；显式在线绑定必须与定义级精确表单版本一致。 */
export function validateBindingConsistency(
  binding: null | undefined | WorkflowFormBinding,
  defaultBinding: null | WorkflowFormBinding,
  label: string,
  context: ValidationContext,
  field: string,
  stepId?: string,
): void {
  if (binding === undefined) return;
  const error = validateFormBinding(binding);
  if (error) {
    context.addError(`${label}表单绑定错误：${error}`, { stepId, field });
    return;
  }
  if (binding?.kind !== 'ONLINE') return;
  if (defaultBinding?.kind !== 'ONLINE') {
    context.addError(`${label}绑定了在线表单，但流程未绑定默认在线表单`, {
      stepId,
      field,
    });
    return;
  }
  if (
    binding.formId !== defaultBinding.formId ||
    binding.formVersionId !== defaultBinding.formVersionId
  ) {
    context.addError(
      `${label}绑定的在线表单或版本与流程默认绑定不一致，同一流程只能使用一份精确在线表单`,
      { stepId, field },
    );
  }
}
