/** condition-v1 JSON AST：仅描述可视化条件，不承担表达式执行。 */

import type { WorkflowConditionOperator } from './form-field-descriptor.js';

import { validateConditionPath } from './condition-path.js';
import {
  CONDITION_OPERATOR_LABELS,
  CONDITION_OPERATORS,
} from './form-field-descriptor.js';

export const CONDITION_AST_PREFIX = 'condition-v1@@';
export const CONDITION_AST_MAX_DEPTH = 5;
export const CONDITION_AST_MAX_NODES = 100;
export const CONDITION_AST_MAX_GROUP_CHILDREN = 20;
export const CONDITION_AST_MAX_LENGTH = 3800;

export type ConditionScalar = boolean | number | string;
export type ConditionComparisonValue = ConditionScalar | ConditionScalar[];

export interface ConditionCompareAst {
  field: string;
  op: 'compare';
  operator: WorkflowConditionOperator;
  value: ConditionComparisonValue;
}

export interface ConditionGroupAst {
  children: ConditionAst[];
  op: 'all' | 'any';
}

export type ConditionAst = ConditionCompareAst | ConditionGroupAst;

const SYMBOLS: Record<WorkflowConditionOperator, string> = {
  between: '介于',
  eq: '=',
  ge: '≥',
  gt: '>',
  in: '∈',
  le: '≤',
  lt: '<',
  ne: '≠',
  notBetween: '不介于',
  notIn: '∉',
  notLike: '不包含',
  like: '包含',
};

export function isConditionAstEnvelope(raw?: null | string): boolean {
  return (raw ?? '').trim().startsWith(CONDITION_AST_PREFIX);
}

/** 解码并执行完整结构校验；无效 AST 不静默降级为表达式。 */
export function decodeConditionAst(raw?: null | string): {
  ast: ConditionAst | null;
  error: null | string;
} {
  const text = (raw ?? '').trim();
  if (!isConditionAstEnvelope(text)) return { ast: null, error: null };
  if (text.length > CONDITION_AST_MAX_LENGTH) {
    return {
      ast: null,
      error: `条件超过 ${CONDITION_AST_MAX_LENGTH} 字符限制`,
    };
  }
  const body = text.slice(CONDITION_AST_PREFIX.length);
  if (!body) return { ast: null, error: '条件 AST 不能为空' };
  let parsed: unknown;
  try {
    parsed = JSON.parse(body);
  } catch {
    return { ast: null, error: '条件 AST 不是合法 JSON' };
  }
  const error = validateConditionAst(parsed);
  return error
    ? { ast: null, error }
    : { ast: parsed as ConditionAst, error: null };
}

/** 序列化 AST；结构或体积非法时抛出中文错误。 */
export function serializeConditionAst(ast: ConditionAst): string {
  const error = validateConditionAst(ast);
  if (error) throw new Error(error);
  const raw = `${CONDITION_AST_PREFIX}${JSON.stringify(ast)}`;
  if (raw.length > CONDITION_AST_MAX_LENGTH) {
    throw new Error(`条件超过 ${CONDITION_AST_MAX_LENGTH} 字符限制`);
  }
  return raw;
}

function isScalar(value: unknown): value is ConditionScalar {
  return (
    typeof value === 'string' ||
    typeof value === 'boolean' ||
    (typeof value === 'number' && Number.isFinite(value))
  );
}

function hasOnlyKeys(
  value: Record<string, unknown>,
  keys: readonly string[],
): boolean {
  return Object.keys(value).every((key) => keys.includes(key));
}

/** 校验深度、总节点数、组大小、路径、运算符和 JSON 值形状。 */
export function validateConditionAst(value: unknown): null | string {
  let nodes = 0;
  const ancestors = new WeakSet<object>();

  const visit = (node: unknown, depth: number): null | string => {
    if (depth > CONDITION_AST_MAX_DEPTH)
      return `条件嵌套超过 ${CONDITION_AST_MAX_DEPTH} 层限制`;
    if (!node || typeof node !== 'object' || Array.isArray(node))
      return '条件节点必须是对象';
    if (ancestors.has(node)) return '条件节点不能循环引用';
    nodes += 1;
    if (nodes > CONDITION_AST_MAX_NODES)
      return `条件节点超过 ${CONDITION_AST_MAX_NODES} 个限制`;
    ancestors.add(node);
    const item = node as Record<string, unknown>;
    let error: null | string = null;
    if (item.op === 'compare') {
      if (!hasOnlyKeys(item, ['field', 'op', 'operator', 'value']))
        return '比较条件包含不支持的属性';
      error = validateConditionPath(item.field);
      if (error) return error;
      if (
        typeof item.operator !== 'string' ||
        !(CONDITION_OPERATORS as readonly string[]).includes(item.operator)
      ) {
        return '条件运算符非法';
      }
      const operator = item.operator as WorkflowConditionOperator;
      if (operator === 'between' || operator === 'notBetween') {
        if (
          !Array.isArray(item.value) ||
          item.value.length !== 2 ||
          !item.value.every(isScalar)
        ) {
          return '区间条件必须包含两个标量值';
        }
      } else if (operator === 'in' || operator === 'notIn') {
        if (
          !Array.isArray(item.value) ||
          item.value.length === 0 ||
          !item.value.every(isScalar)
        ) {
          return '集合条件必须包含非空标量数组';
        }
      } else if (!isScalar(item.value)) {
        return '比较值必须是 JSON 标量';
      }
    } else if (item.op === 'all' || item.op === 'any') {
      if (!hasOnlyKeys(item, ['children', 'op']))
        return '条件组包含不支持的属性';
      if (!Array.isArray(item.children) || item.children.length === 0)
        return '条件组必须至少包含一个子条件';
      if (item.children.length > CONDITION_AST_MAX_GROUP_CHILDREN) {
        return `条件组子项超过 ${CONDITION_AST_MAX_GROUP_CHILDREN} 个限制`;
      }
      for (const child of item.children) {
        error = visit(child, depth + 1);
        if (error) return error;
      }
    } else {
      return '条件节点 op 仅支持 compare/all/any';
    }
    ancestors.delete(node);
    return null;
  };

  return visit(value, 1);
}

/** 先序遍历所有比较节点，供发布预检复用。 */
export function walkConditionAst(
  ast: ConditionAst,
  visitor: (node: ConditionCompareAst) => void,
): void {
  if (ast.op === 'compare') {
    visitor(ast);
    return;
  }
  ast.children.forEach((child) => walkConditionAst(child, visitor));
}

export function conditionAstSummary(ast: ConditionAst): string {
  if (ast.op === 'compare') {
    return `${ast.field} ${SYMBOLS[ast.operator]} ${formatConditionValue(ast.value)}`;
  }
  const separator = ast.op === 'all' ? ' 且 ' : ' 或 ';
  return `(${ast.children.map(conditionAstSummary).join(separator)})`;
}

function formatConditionValue(value: ConditionComparisonValue): string {
  if (value === null) return '空';
  if (Array.isArray(value))
    return value.map((item) => formatConditionValue(item)).join('、');
  if (typeof value === 'boolean') return value ? 'true' : 'false';
  return String(value);
}

export function conditionOperatorLabel(
  operator: WorkflowConditionOperator,
): string {
  return CONDITION_OPERATOR_LABELS[operator];
}
