import type { WorkflowFormBinding } from '@mud/contracts/workflow';

import type { ConditionCompareAst } from '../condition-ast.js';
import type { WorkflowFieldDescriptor } from '../form-field-descriptor.js';
import type {
  ApprovalStep,
  BranchStep,
  FlowDocument,
  FlowIssue,
  FlowStep,
} from './types.js';

/**
 * 前端结构与业务规则校验（与后端 FlowDefinitionRules 对齐）。
 */
import { decodeConditionAst, walkConditionAst } from '../condition-ast.js';
import { parseConditionPath } from '../condition-path.js';
import {
  validateBusinessFormDescriptor,
  validateFormBinding,
} from '../form-binding.js';
import { validateFieldDescriptor } from '../form-field-descriptor.js';
import {
  validateAssignmentExpression,
  validateConditionDsl,
} from './condition.js';
import {
  FIELD_PERMISSION_EXT_CODE,
  parseFieldPermissions,
} from './field-permission.js';
import { branchEndCode, branchStartCode } from './layout.js';
import { extText } from './summary.js';
import { SYSTEM_VARIABLE_DESCRIPTORS, SYSTEM_VARIABLES } from './variables.js';

export interface ValidateDocumentOptions {
  /** 已加载的统一字段描述符；业务表单无目录时不传，避免误拒合法变量。 */
  fieldDescriptors?: readonly WorkflowFieldDescriptor[];
  /** 绑定 route 是否已在共享清单登记；仅 BUSINESS 且为 false 时产非阻断 warning。 */
  routeRegistered?: boolean;
}

const BUILTIN_DECISION_FIELDS = new Set(
  SYSTEM_VARIABLES.map((item) => item.value),
);

export function validateDocument(
  document: FlowDocument,
  options: ValidateDocumentOptions = {},
): FlowIssue[] {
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
  const bindingError = validateFormBinding(document.formBinding);
  if (bindingError) {
    issues.push({
      level: 'error',
      message: `定义级表单绑定错误：${bindingError}`,
      field: 'formBinding',
    });
  }
  validateBindingConsistency(
    document.applicant.formBinding,
    document.formBinding,
    `发起人节点「${document.applicant.name || document.applicant.id}」`,
    issues,
    'applicant.formBinding',
  );
  // 缺描述符是「配置未完成」而非数据非法：blocking warning，保存时软拦截并给出路引导。
  if (
    document.formBinding?.kind === 'BUSINESS' &&
    document.startExt?.BusinessFormDescriptor === undefined
  ) {
    issues.push({
      level: 'warning',
      message: '业务表单尚未配置字段描述符，点击保存可查看引导',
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
    issues.push({
      level: 'error',
      message: `开始节点业务表单描述符错误：${descriptorError}`,
      field: 'BusinessFormDescriptor',
    });
  } else if (
    rawDescriptor !== undefined &&
    document.formBinding?.kind === 'BUSINESS'
  ) {
    const fields = (rawDescriptor as { fields?: unknown }).fields;
    if (Array.isArray(fields) && fields.length === 0) {
      issues.push({
        level: 'warning',
        message: '业务表单描述符尚未声明任何字段',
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
    issues.push({
      level: 'warning',
      message: `业务路由 ${document.formBinding.route} 未在共享清单登记，运行时将无法进入，需业务端先完成注册`,
      field: 'formBinding',
      anchor: 'basic',
    });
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

  const descriptorsByPath = new Map<string, WorkflowFieldDescriptor>();
  for (const descriptor of options.fieldDescriptors ?? []) {
    const descriptorError = validateFieldDescriptor(descriptor);
    if (descriptorError) {
      issues.push({
        level: 'error',
        message: `字段描述符错误：${descriptorError}`,
      });
      continue;
    }
    if (descriptorsByPath.has(descriptor.path)) {
      issues.push({
        level: 'error',
        message: `字段路径重复：${descriptor.path}`,
      });
    } else {
      descriptorsByPath.set(descriptor.path, descriptor);
    }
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
    // 子流程节点不挂办理人/表单：配置项全部在 node.ext，独占一套规则
    if (nodeKindOf(step) === 'subProcess') {
      validateSubProcess(step, issues);
      context.preceding.push(step.id);
      return;
    }
    validateBindingConsistency(
      step.formBinding,
      document.formBinding,
      `节点「${step.name || step.id}」`,
      issues,
      'formBinding',
      step.id,
    );
    validateNodeFieldPermissions(
      step,
      descriptorsByPath,
      issues,
      options.fieldDescriptors !== undefined,
    );
    const timeoutError = timeoutActionError(step);
    if (timeoutError) {
      issues.push({
        level: 'error',
        message: `节点「${step.name || step.id}」${timeoutError}`,
        stepId: step.id,
        field: 'timeoutAction',
      });
    }
    if (
      nodeKindOf(step) !== 'automation' &&
      !(step.permissionFlag ?? []).some(Boolean)
    ) {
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
    // 网关开始/结束本身也是节点，参与编码唯一性校验；
    // 直接汇聚到流程结束节点的分支块不会生成结束网关。
    const mergedToEnd = branchEndCode(step) === (document.endCode || 'end');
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
        message: step.decision
          ? '规则集至少需要一条条件规则与一条 else 规则'
          : '分支至少需要 2 条',
        stepId: step.id,
        field: 'branch',
      });
    }
    if (step.decision) {
      validateDecision(
        step,
        issues,
        descriptorsByPath,
        options.fieldDescriptors !== undefined,
      );
    }
    if (mergedToEnd && index < length - 1) {
      issues.push({
        level: 'error',
        message: '该分支直接汇聚到结束节点，其后不能再插入步骤',
        stepId: step.id,
        field: 'branch',
      });
    }
    if (step.gateway === 'serial' && !step.decision) {
      const defaultCount = step.branches.filter(
        (branch) => !(branch.condition ?? '').trim(),
      ).length;
      if (defaultCount === 0) {
        issues.push({
          level: 'warning',
          message: '条件分支未设置默认条件（其他情况），发布将被阻断',
          stepId: step.id,
          field: 'branch',
        });
      } else if (defaultCount > 1) {
        issues.push({
          level: 'warning',
          message: `条件分支存在 ${defaultCount} 条默认条件（其他情况），只允许保留一条，发布将被阻断`,
          stepId: step.id,
          field: 'branch',
        });
      }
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
      const decoded = decodeConditionAst(branch.condition);
      if (decoded.ast) {
        walkConditionAst(decoded.ast, (comparison) => {
          const error = validateComparison(
            comparison,
            descriptorsByPath,
            options.fieldDescriptors !== undefined,
          );
          if (error) {
            issues.push({
              level: 'error',
              message: `第 ${branchIndex + 1} 条分支条件错误：${error}`,
              stepId: step.id,
              branchId: branch.id,
              field: 'condition',
            });
          }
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

/** 节点 undefined 表示跟随；显式在线绑定必须与定义级精确表单版本一致。 */
function validateBindingConsistency(
  binding: null | undefined | WorkflowFormBinding,
  defaultBinding: null | WorkflowFormBinding,
  label: string,
  issues: FlowIssue[],
  field: string,
  stepId?: string,
): void {
  if (binding === undefined) return;
  const error = validateFormBinding(binding);
  if (error) {
    issues.push({
      level: 'error',
      message: `${label}表单绑定错误：${error}`,
      stepId,
      field,
    });
    return;
  }
  if (binding?.kind !== 'ONLINE') return;
  if (defaultBinding?.kind !== 'ONLINE') {
    issues.push({
      level: 'error',
      message: `${label}绑定了在线表单，但流程未绑定默认在线表单`,
      stepId,
      field,
    });
    return;
  }
  if (
    binding.formId !== defaultBinding.formId ||
    binding.formVersionId !== defaultBinding.formVersionId
  ) {
    issues.push({
      level: 'error',
      message: `${label}绑定的在线表单或版本与流程默认绑定不一致，同一流程只能使用一份精确在线表单`,
      stepId,
      field,
    });
  }
}

/** 规则集：else 唯一且居末，赋值目标存在且表达式通过安全解析器校验。 */
function validateDecision(
  step: BranchStep,
  issues: FlowIssue[],
  descriptorsByPath: Map<string, WorkflowFieldDescriptor>,
  hasFieldCatalog: boolean,
): void {
  const fieldSet = hasFieldCatalog
    ? new Set([...BUILTIN_DECISION_FIELDS, ...descriptorsByPath.keys()])
    : null;
  const label = step.name?.trim() || '规则集';
  const elseIndexes = step.branches
    .map((branch, index) => ((branch.condition ?? '').trim() ? -1 : index))
    .filter((index) => index >= 0);
  if (elseIndexes.length !== 1) {
    issues.push({
      level: 'error',
      message: `规则集「${label}」必须且只能配置一条 else 规则（条件留空）`,
      stepId: step.id,
      field: 'branch',
    });
  } else if (elseIndexes[0] !== step.branches.length - 1) {
    issues.push({
      level: 'error',
      message: `规则集「${label}」else 规则必须位于最后`,
      stepId: step.id,
      field: 'branch',
    });
  }

  step.branches.forEach((branch, index) => {
    (branch.assignments ?? []).forEach((item, assignmentIndex) => {
      const position = `第 ${index + 1} 条规则第 ${assignmentIndex + 1} 个赋值`;
      if (!item.variable.trim()) {
        issues.push({
          level: 'error',
          message: `规则集「${label}」${position}缺少变量名`,
          stepId: step.id,
          branchId: branch.id,
          field: 'assignments',
        });
      }
      if (
        fieldSet &&
        item.variable.trim() &&
        !fieldSet.has(item.variable.trim())
      ) {
        issues.push({
          level: 'error',
          message: `规则集「${label}」${position}的目标字段不存在：${item.variable.trim()}`,
          stepId: step.id,
          branchId: branch.id,
          field: 'assignments',
        });
      } else {
        const descriptor = descriptorsByPath.get(item.variable.trim());
        if (descriptor && !descriptor.permissionable) {
          issues.push({
            level: 'error',
            message: `规则集「${label}」${position}的目标字段不可赋值：${item.variable.trim()}`,
            stepId: step.id,
            branchId: branch.id,
            field: 'assignments',
          });
        }
      }
      if (!item.expression.trim()) {
        issues.push({
          level: 'error',
          message: `规则集「${label}」${position}缺少表达式`,
          stepId: step.id,
          branchId: branch.id,
          field: 'assignments',
        });
      } else {
        const expressionError = validateAssignmentExpression(item.expression);
        if (expressionError) {
          issues.push({
            level: 'error',
            message: `规则集「${label}」${position}表达式错误：${expressionError}`,
            stepId: step.id,
            branchId: branch.id,
            field: 'assignments',
          });
        }
      }
    });
  });
}

/** AST 比较与描述符的字段、运算符、类型、静态选项一致性校验。 */
function validateComparison(
  comparison: ConditionCompareAst,
  descriptors: Map<string, WorkflowFieldDescriptor>,
  hasFieldCatalog: boolean,
): null | string {
  const path = parseConditionPath(comparison.field);
  if (!path) return '条件字段路径非法';
  if (path.root !== 'formData') {
    if (path.segments.length > 0) return '条件字段路径非法';
    const descriptor = SYSTEM_VARIABLE_DESCRIPTORS.find(
      (item) => item.path === comparison.field,
    );
    if (!descriptor) return `系统变量不存在：${comparison.field}`;
    return validateDescriptorComparison(
      comparison.field,
      comparison,
      descriptor,
    );
  }
  if (!hasFieldCatalog) return null;
  const fieldPath = path.segments
    .map((segment) =>
      segment.kind === 'key' ? segment.key : `[${segment.index}]`,
    )
    .reduce<string>(
      (result, segment) =>
        segment.startsWith('[')
          ? `${result}${segment}`
          : result
            ? `${result}.${segment}`
            : segment,
      '',
    );
  const descriptor = descriptors.get(fieldPath);
  if (!descriptor) return `字段未声明：${comparison.field}`;
  return validateDescriptorComparison(fieldPath, comparison, descriptor);
}

function validateDescriptorComparison(
  fieldPath: string,
  comparison: ConditionCompareAst,
  descriptor: WorkflowFieldDescriptor,
): null | string {
  if (!descriptor.conditionable) {
    return descriptor.unsupportedReason ?? `字段 ${fieldPath} 不支持条件`;
  }
  if (!descriptor.allowedOperators.includes(comparison.operator)) {
    return `字段 ${fieldPath} 不支持运算符 ${comparison.operator}`;
  }
  const values = Array.isArray(comparison.value)
    ? comparison.value
    : [comparison.value];
  if (values.some((value) => !matchesDescriptorValue(value, descriptor))) {
    return `字段 ${fieldPath} 的比较值类型或形状不匹配`;
  }
  if (descriptor.options?.length) {
    const invalid = values.some(
      (value) =>
        value !== null &&
        !descriptor.options?.some(
          (option) => option.value === value && !option.disabled,
        ),
    );
    if (invalid) return `字段 ${fieldPath} 的比较值不在有效静态选项中`;
  }
  return null;
}

function matchesDescriptorValue(
  value: unknown,
  descriptor: WorkflowFieldDescriptor,
): boolean {
  switch (descriptor.valueType) {
    case 'boolean':
      return typeof value === 'boolean';
    case 'date':
    case 'datetime':
    case 'dept':
    case 'string':
    case 'user':
      return typeof value === 'string';
    case 'number':
      return typeof value === 'number' && Number.isFinite(value);
    default:
      return false;
  }
}

function validateNodeFieldPermissions(
  step: ApprovalStep,
  descriptors: Map<string, WorkflowFieldDescriptor>,
  issues: FlowIssue[],
  hasFieldCatalog: boolean,
): void {
  if (!hasFieldCatalog || step.ext?.[FIELD_PERMISSION_EXT_CODE] === undefined)
    return;
  for (const row of parseFieldPermissions(
    step.ext[FIELD_PERMISSION_EXT_CODE],
  )) {
    const descriptor = descriptors.get(row.field);
    if (!descriptor) {
      issues.push({
        level: 'error',
        message: `节点「${step.name || step.id}」字段权限目标不存在：${row.field}`,
        stepId: step.id,
        field: FIELD_PERMISSION_EXT_CODE,
      });
    } else if (!descriptor.permissionable) {
      issues.push({
        level: 'error',
        message: `节点「${step.name || step.id}」字段不支持权限配置：${row.field}`,
        stepId: step.id,
        field: FIELD_PERMISSION_EXT_CODE,
      });
    }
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

function validateSubProcess(step: ApprovalStep, issues: FlowIssue[]): void {
  const label = step.name || step.id;
  const code = extText(step.ext, 'SubProcessCode').trim();
  if (!code) {
    issues.push({
      level: 'error',
      message: `子流程节点「${label}」必须选择子流程`,
      stepId: step.id,
      field: 'subProcessCode',
    });
  }
  const policy = (
    extText(step.ext, 'SubProcessVersionPolicy').trim() || 'latest'
  ).toLowerCase();
  if (policy !== 'latest' && policy !== 'fixed') {
    issues.push({
      level: 'error',
      message: `子流程节点「${label}」版本策略无效，仅支持 latest / fixed`,
      stepId: step.id,
      field: 'subProcessVersion',
    });
  } else if (
    policy === 'fixed' &&
    !extText(step.ext, 'SubProcessVersion').trim()
  ) {
    issues.push({
      level: 'error',
      message: `子流程节点「${label}」固定版本策略必须填写版本号`,
      stepId: step.id,
      field: 'subProcessVersion',
    });
  }
  const inputError = mappingError(extText(step.ext, 'SubProcessInput'));
  if (inputError) {
    issues.push({
      level: 'error',
      message: `子流程节点「${label}」输入映射格式错误：${inputError}（应为 目标=来源）`,
      stepId: step.id,
      field: 'subProcessInput',
    });
  }
  const outputError = mappingError(extText(step.ext, 'SubProcessOutput'));
  if (outputError) {
    issues.push({
      level: 'error',
      message: `子流程节点「${label}」输出映射格式错误：${outputError}（应为 目标=来源）`,
      stepId: step.id,
      field: 'subProcessOutput',
    });
  }
}

function timeoutActionError(step: ApprovalStep): null | string {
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

function validateAutomation(step: ApprovalStep, issues: FlowIssue[]): void {
  const actions = step.automation ?? [];
  if (actions.length === 0) {
    // 损坏原文尚未编辑时允许原样保存，由 NodeKindPanel 展示诊断，避免打开保存一次丢配置。
    if (
      step.automation === undefined &&
      step.ext?.AutomationEnum !== undefined
    ) {
      return;
    }
    issues.push({
      level: 'error',
      message: `自动化节点「${step.name || step.id}」至少需要配置一个动作`,
      stepId: step.id,
      field: 'automation',
    });
    return;
  }
  actions.forEach((action, actionIndex) => {
    if (
      action.type === 'http' &&
      !action.connectorCode?.trim() &&
      !isAbsoluteHttpUrl(action.url)
    ) {
      issues.push({
        level: 'error',
        message: `自动化节点「${step.name || step.id}」第 ${actionIndex + 1} 个 HTTP 动作必须使用 HTTP(S) 绝对地址，或选择连接器`,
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
