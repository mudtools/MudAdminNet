/**
 * 条件 DSL 编解码与摘要。
 *
 * 兼容后端 skipCondition：
 * - 比较类：`eq|ne|gt|ge|lt|le|like|notLike @@ 变量|值`
 * - 表达式：`spel@@` / `snel@@` / `default@@`
 * - 空串：其他情况（兜底）
 */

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
export type ConditionType = '' | ComparisonType | ConditionExpressionType;

export interface ConditionParts {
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

export function isComparisonType(type: string): type is ComparisonType {
  return (COMPARISON_TYPES as readonly string[]).includes(type);
}

export function isExpressionType(
  type: string,
): type is ConditionExpressionType {
  return (EXPRESSION_TYPES as readonly string[]).includes(type);
}

/** 解析条件；空串返回 type='' 表示其他情况 */
export function parseCondition(raw?: null | string): ConditionParts {
  const value = (raw ?? '').trim();
  if (!value) return { type: '', variable: '', value: '' };
  // 后端兼容无前缀的纯布尔表达式（如 #leaveDays > 2），按 spel 归一化避免条件丢失
  if (!value.includes('@@')) {
    return { type: 'spel', variable: '', value };
  }
  const [type = '', body = ''] = value.split('@@');
  if (isExpressionType(type)) {
    return { type, variable: '', value: body };
  }
  if (isComparisonType(type)) {
    const [variable = '', conditionValue = ''] = body.split('|');
    return { type, variable, value: conditionValue };
  }
  return { type: '', variable: '', value: '' };
}

/** 组装条件；空 type 返回空串（其他情况） */
export function buildCondition(parts: ConditionParts): string {
  const { type, variable, value } = parts;
  if (!type) return '';
  if (isExpressionType(type)) return `${type}@@${value ?? ''}`;
  return `${type}@@${variable ?? ''}|${value ?? ''}`;
}

/** 条件可读摘要 */
export function conditionSummary(raw?: null | string): string {
  const parts = parseCondition(raw);
  if (!parts.type) return '其他情况';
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

/** 轻量语法校验；返回 null 表示通过 */
export function validateConditionDsl(raw?: null | string): null | string {
  const text = (raw ?? '').trim();
  if (!text) return null;
  if (!text.includes('@@')) {
    // 纯布尔表达式：后端同样支持，仅做括号校验
    return isBalanced(text) ? null : '表达式括号不匹配';
  }
  const parts = parseCondition(text);
  if (!parts.type) {
    return `不支持的条件类型：${text.split('@@')[0] || '(空)'}`;
  }
  if (isComparisonType(parts.type)) {
    if (!parts.variable) return '请填写条件变量';
    if (!parts.value) return '请填写条件值';
    return null;
  }
  if (!parts.value) return '请填写条件表达式';
  if (!isBalanced(parts.value)) return '表达式括号不匹配';
  return null;
}

function isBalanced(expression: string): boolean {
  let parentheses = 0;
  let braces = 0;
  for (const char of expression) {
    if (char === '(') parentheses++;
    if (char === ')') parentheses--;
    if (char === '{') braces++;
    if (char === '}') braces--;
    if (parentheses < 0 || braces < 0) return false;
  }
  return parentheses === 0 && braces === 0;
}
