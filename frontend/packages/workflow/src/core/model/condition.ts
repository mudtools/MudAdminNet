/**
 * 条件 DSL 编解码与摘要。
 *
 * 兼容后端 skipCondition：
 * - 比较类：`eq|ne|gt|ge|lt|le|like|notLike @@ 变量|值`
 * - 表达式：`spel@@` / `snel@@` / `default@@`
 * - 空串：其他情况（兜底）
 */

import type { ConditionAst } from '../condition-ast.js';

import {
  CONDITION_AST_PREFIX,
  conditionAstSummary,
  decodeConditionAst,
  isConditionAstEnvelope,
  serializeConditionAst,
} from '../condition-ast.js';
import { validateFormulaExpression } from '../formula.js';

export const COMPARISON_TYPES = [
  'eq',
  'ne',
  'gt',
  'ge',
  'lt',
  'le',
  'like',
  'notLike',
] as const;

export const EXPRESSION_TYPES = ['spel', 'snel', 'default'] as const;

export type ComparisonType = (typeof COMPARISON_TYPES)[number];
export type ConditionExpressionType = (typeof EXPRESSION_TYPES)[number];
export type ConditionType =
  '' | 'condition-v1' | ComparisonType | ConditionExpressionType;

export interface ConditionParts {
  /** AST 模式的类型化节点；旧 DSL/表达式模式不设置。 */
  ast?: ConditionAst;
  type: ConditionType;
  variable: string;
  value: string;
}

const OPERATOR_LABEL: Record<ComparisonType, string> = {
  eq: '=',
  ne: '≠',
  gt: '>',
  ge: '≥',
  lt: '<',
  le: '≤',
  like: '包含',
  notLike: '不包含',
};

function normalizeType(type: string): string {
  const normalized = type.trim().toLowerCase();
  return normalized === 'notlike' ? 'notLike' : normalized;
}

export function isComparisonType(type: string): type is ComparisonType {
  return (COMPARISON_TYPES as readonly string[]).includes(normalizeType(type));
}

export function isExpressionType(
  type: string,
): type is ConditionExpressionType {
  return (EXPRESSION_TYPES as readonly string[]).includes(normalizeType(type));
}

/** 解析条件；空串返回 type='' 表示其他情况 */
export function parseCondition(raw?: null | string): ConditionParts {
  const value = (raw ?? '').trim();
  if (!value) return { type: '', variable: '', value: '' };
  // 后端兼容无前缀的纯布尔表达式（如 #leaveDays > 2），按 spel 归一化避免条件丢失
  if (isConditionAstEnvelope(value)) {
    const body = value.slice(CONDITION_AST_PREFIX.length).trim();
    const decoded = decodeConditionAst(value);
    const ast = decoded.ast;
    return {
      type: 'condition-v1',
      variable: ast?.op === 'compare' ? ast.field : '',
      value: ast?.op === 'compare' ? JSON.stringify(ast.value) : body,
      ...(ast ? { ast } : {}),
    };
  }
  if (!value.includes('@@')) {
    return { type: 'spel', variable: '', value };
  }
  const separator = value.indexOf('@@');
  const rawType = value.slice(0, separator).trim();
  const type = normalizeType(rawType);
  const body = value.slice(separator + 2).trim();
  if (isExpressionType(type)) {
    return { type, variable: '', value: body };
  }
  if (isComparisonType(type)) {
    const divider = body.indexOf('|');
    return {
      type,
      variable: divider < 0 ? body : body.slice(0, divider).trim(),
      value: divider < 0 ? '' : body.slice(divider + 1).trim(),
    };
  }
  return { type: '', variable: '', value: '' };
}

/** 组装条件；空 type 返回空串（其他情况） */
export function buildCondition(parts: ConditionParts): string {
  const { type, variable, value } = parts;
  if (!type) return '';
  if (type === 'condition-v1') {
    if (parts.ast) return serializeConditionAst(parts.ast);
    return value ? `${CONDITION_AST_PREFIX}${value}` : '';
  }
  if (isExpressionType(type)) return `${type}@@${value ?? ''}`;
  return `${type}@@${variable ?? ''}|${value ?? ''}`;
}

/** 条件可读摘要 */
export function conditionSummary(raw?: null | string): string {
  const parts = parseCondition(raw);
  if (!parts.type) return '其他情况';
  if (parts.type === 'condition-v1') {
    return parts.ast ? conditionAstSummary(parts.ast) : '条件格式错误';
  }
  if (isExpressionType(parts.type)) {
    if (!parts.value) return '其他情况';
    if (parts.type === 'default') return `默认: ${parts.value}`;
    return `${parts.type === 'spel' ? 'SpEL' : 'SNEL'}: ${parts.value}`;
  }
  if (!parts.variable && !parts.value) return '未设置条件';
  return `${parts.variable || '变量'} ${OPERATOR_LABEL[parts.type]} ${parts.value}`;
}

/** 是否「其他情况」 */
export function isOtherwiseCondition(raw?: null | string): boolean {
  return parseCondition(raw).type === '';
}

/** 条件/票签表达式校验：复用安全公式解析器，递归检查模板内的表达式。 */
export function validateWorkflowExpression(expression: string): null | string {
  const text = expression.trim();
  if (!text) return '请填写条件表达式';
  const wrapped = wrappedTemplate(text);
  if (wrapped) {
    return validateWorkflowExpression(wrapped.inner);
  }
  if (text.includes('${') || text.includes('#{')) {
    return validateTemplateSegments(text, true);
  }
  return validateFormulaExpression(text, { allowBeanCalls: true });
}

/** 决策赋值模板校验：允许纯文本与 ${变量}/#{表达式} 混排。 */
export function validateAssignmentExpression(
  expression: string,
): null | string {
  const text = expression.trim();
  if (!text) return '请填写表达式';
  const wrapped = wrappedTemplate(text);
  if (wrapped) {
    if (wrapped.prefix === '#')
      return validateWorkflowExpression(wrapped.inner);
    if (!wrapped.inner) return '公式模板内容不能为空';
    return null;
  }
  if (text.includes('${') || text.includes('#{')) {
    return validateTemplateSegments(text, false);
  }
  return validateFormulaExpression(text, { allowBeanCalls: true });
}

/** 条件 DSL 语法校验；返回 null 表示通过。 */
export function validateConditionDsl(raw?: null | string): null | string {
  const text = (raw ?? '').trim();
  if (!text) return null;
  if (isConditionAstEnvelope(text)) return decodeConditionAst(text).error;
  if (!text.includes('@@')) return validateWorkflowExpression(text);
  const separator = text.indexOf('@@');
  const parts = parseCondition(text);
  if (!parts.type) {
    return `不支持的条件类型：${text.slice(0, separator).trim() || '(空)'}`;
  }
  if (isComparisonType(parts.type)) {
    return text.slice(separator + 2).includes('|')
      ? null
      : '条件表达式格式应为[变量|值]';
  }
  return parts.value ? validateWorkflowExpression(parts.value) : null;
}

function wrappedTemplate(
  text: string,
): null | { inner: string; prefix: '#' | '$' } {
  if (!['#', '$'].includes(text[0] ?? '') || text[1] !== '{') return null;
  const end = findTemplateEnd(text, 2);
  return end === text.length - 1
    ? { inner: text.slice(2, end).trim(), prefix: text[0] as '#' | '$' }
    : null;
}

function validateTemplateSegments(
  text: string,
  expressionSemantics: boolean,
): null | string {
  let index = 0;
  while (index < text.length) {
    const prefix = text[index];
    if ((prefix === '#' || prefix === '$') && text[index + 1] === '{') {
      const end = findTemplateEnd(text, index + 2);
      if (end < 0) return `表达式模板缺少右括号[${text}]`;
      const inner = text.slice(index + 2, end).trim();
      if (!inner) return '公式模板内容不能为空';
      if (prefix === '#' || expressionSemantics) {
        const error = validateWorkflowExpression(inner);
        if (error) return error;
      }
      index = end + 1;
      continue;
    }
    index += 1;
  }
  return null;
}

/** 定位模板右括号，忽略字符串与嵌套花括号。 */
function findTemplateEnd(text: string, start: number): number {
  let depth = 0;
  let quote = '';
  for (let index = start; index < text.length; index += 1) {
    const current = text[index];
    if (quote) {
      if (current === '\\') {
        index += 1;
      } else if (current === quote) {
        quote = '';
      }
      continue;
    }
    if (current === "'" || current === '"') {
      quote = current;
      continue;
    }
    if (current === '{') {
      depth += 1;
      continue;
    }
    if (current === '}') {
      if (depth === 0) return index;
      depth -= 1;
    }
  }
  return -1;
}
