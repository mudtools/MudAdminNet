/** 节点/子规则/字段重复/危险键校验：与后端 WorkflowFormRuleValidator 同口径。 */

import { CALCULATE_KEYS, validateFormulaExpression } from '../formula.js';
import {
  ALLOWED_KEYS,
  ALLOWED_TYPES,
  BILL_CODE_PROP_KEYS,
  BILL_RULE_CODE_PATTERN,
  FIELD_PATTERN,
  FORBIDDEN_KEYS,
  MAX_DEPTH,
  MAX_NODES,
  NON_CALCULABLE_TYPES,
  REMOTE_SOURCE_KEY_PATTERN,
  SUBFORM_TYPES,
} from './manifest.js';
import {
  REMOTE_SELECT_PROP_KEYS,
  UPLOAD_PROP_KEYS,
} from './normalize-props.js';
import { subRulesOf } from './tree.js';
import { validateValidateEntry } from './validate-graph.js';

const FORBIDDEN_KEY_SET = new Set(
  FORBIDDEN_KEYS.map((key) => key.toLowerCase()),
);

export function validateNodes(
  nodes: any[],
  depth: number,
  errors: string[],
  getCount: () => number,
  increment: () => void,
  allowPrimitives = true,
  allowCalculate = true,
  insideSubForm = false,
): void {
  if (depth > MAX_DEPTH) {
    errors.push(`表单嵌套层级超过 ${MAX_DEPTH} 层限制`);
    return;
  }
  const fields = new Set<string>();
  for (const node of nodes) {
    increment();
    if (getCount() > MAX_NODES) {
      errors.push(`表单控件数量超过 ${MAX_NODES} 个限制`);
      return;
    }
    // 展示型控件（aDivider 等）的 children 允许纯文本；子表单子规则只能是控件节点
    if (
      typeof node === 'string' ||
      typeof node === 'number' ||
      typeof node === 'boolean'
    ) {
      if (!allowPrimitives) {
        errors.push('子表单子规则必须是 JSON 对象');
      }
      continue;
    }
    if (!node || typeof node !== 'object' || Array.isArray(node)) {
      errors.push('表单控件节点必须是 JSON 对象');
      continue;
    }
    if (typeof node.type !== 'string') {
      errors.push('表单控件缺少 type');
      continue;
    }
    if (!(ALLOWED_TYPES as readonly string[]).includes(node.type)) {
      errors.push(
        `字段 ${node.field ?? node.type} 不允许使用 ${node.type} 类型`,
      );
    }
    const label = node.field ?? node.type;
    const isSubForm = SUBFORM_TYPES.has(node.type);
    const rules = subRulesOf(node);
    if (isSubForm) {
      if (node.children !== undefined) {
        errors.push(`字段 ${label} 的子规则必须放在 props.rule`);
      }
      if (typeof node.field !== 'string') {
        errors.push(`字段 ${label} 缺少 field`);
      }
      if (node.props?.rule !== undefined && !rules) {
        errors.push(`字段 ${label} 的 props.rule 必须是数组`);
      }
    } else if (node.props?.rule !== undefined) {
      errors.push(`字段 ${label} 不允许在 props 中定义 rule`);
    }
    if (node.type === 'upload') {
      if (node.children !== undefined) {
        errors.push(`字段 ${label} 是附件控件，不能包含子节点`);
      }
      if (isPlainRecord(node.props)) {
        for (const key of Object.keys(node.props)) {
          if (!UPLOAD_PROP_KEYS.has(key)) {
            errors.push(`字段 ${label} 的附件属性 ${key} 不允许`);
          }
        }
      }
    }
    if (node.type === 'remoteSelect') {
      if (!isPlainRecord(node.props)) {
        errors.push(`字段 ${label} 的远程选择控件必须配置 props.sourceKey`);
      } else {
        for (const key of Object.keys(node.props)) {
          if (!REMOTE_SELECT_PROP_KEYS.has(key)) {
            errors.push(`字段 ${label} 的远程选择属性 ${key} 不允许`);
          }
        }
        if (
          typeof node.props.sourceKey !== 'string' ||
          !REMOTE_SOURCE_KEY_PATTERN.test(node.props.sourceKey)
        ) {
          errors.push(
            `字段 ${label} 的远程数据源 sourceKey 非法：只允许字母开头、字母/数字/下划线/短横线`,
          );
        }
      }
    }
    if (node.type === 'billCode') {
      if (insideSubForm) {
        errors.push(`字段 ${label} 是单据编号控件，不能放在子表单或分组内`);
      }
      if (node.children !== undefined) {
        errors.push(`字段 ${label} 是单据编号控件，不能包含子节点`);
      }
      if (typeof node.field !== 'string') {
        errors.push(`字段 ${label} 必须声明 field`);
      }
      if (isPlainRecord(node.props)) {
        for (const [key, value] of Object.entries(node.props)) {
          if (!BILL_CODE_PROP_KEYS.includes(key)) {
            errors.push(`字段 ${label} 的单据编号属性 ${key} 不允许`);
            continue;
          }
          if (key === 'ruleCode') {
            const code = typeof value === 'string' ? value.trim() : null;
            if (code === null) {
              errors.push(`字段 ${label} 的规则编码必须是字符串`);
            } else if (code.length > 0 && !BILL_RULE_CODE_PATTERN.test(code)) {
              errors.push(
                `字段 ${label} 的规则编码非法：仅允许字母/数字/下划线，以字母开头，长度 3~64`,
              );
            }
          }
          if (key === 'placeholder' && typeof value !== 'string') {
            errors.push(`字段 ${label} 的占位提示必须是字符串`);
          }
          if (
            key === 'placeholder' &&
            typeof value === 'string' &&
            value.length > 100
          ) {
            errors.push(`字段 ${label} 的占位提示必须是 100 字以内的字符串`);
          }
          if (key === 'disabled' && typeof value !== 'boolean') {
            errors.push(`字段 ${label} 的 disabled 必须是布尔值`);
          }
        }
      }
    }
    for (const key of Object.keys(node)) {
      if (isForbidden(key)) {
        errors.push(`字段 ${node.field ?? node.type} 不允许使用 ${key} 属性`);
      } else if (key === 'props') {
        validateForbiddenDeep(node.props, node.field ?? node.type, errors);
      } else if (
        !['calculate', 'control', 'info', 'validate'].includes(key) &&
        !(ALLOWED_KEYS as readonly string[]).includes(key)
      ) {
        errors.push(`字段 ${node.field ?? node.type} 包含未允许的键 ${key}`);
      }
    }
    if (node.calculate !== undefined) {
      if (!allowCalculate) {
        errors.push(`字段 ${label} 所在子表单不支持公式计算`);
      } else if (typeof node.field !== 'string') {
        errors.push('公式只能配置在绑定字段的控件上');
      } else if (NON_CALCULABLE_TYPES.has(node.type)) {
        errors.push(`字段 ${node.field} 的类型 ${node.type} 不支持公式计算`);
      } else {
        validateCalculate(node.calculate, label, errors);
      }
    }
    if (node.field !== undefined) {
      if (typeof node.field !== 'string' || !FIELD_PATTERN.test(node.field)) {
        errors.push(
          `字段 ${String(node.field)} 名称非法：仅允许字母/数字/下划线`,
        );
      } else if (fields.has(node.field)) {
        errors.push(`字段 ${node.field} 在同一层级重复`);
      } else {
        fields.add(node.field);
      }
    }
    if (node.validate !== undefined) {
      validateValidateEntry(node.validate, label, errors);
    }
    if (Array.isArray(node.children)) {
      validateNodes(
        node.children,
        depth + 1,
        errors,
        getCount,
        increment,
        true,
        allowCalculate,
        insideSubForm,
      );
    }
    if (isSubForm && rules) {
      validateNodes(
        rules,
        depth + 1,
        errors,
        getCount,
        increment,
        false,
        false,
        true,
      );
    }
  }
}

function isPlainRecord(value: unknown): value is Record<string, any> {
  return Boolean(value) && typeof value === 'object' && !Array.isArray(value);
}

/** 公式配置形状校验：只允许共享词表内的 expr/strict，表达式走同一语法子集。 */
function validateCalculate(calculate: any, label: string, errors: string[]) {
  if (!calculate || typeof calculate !== 'object' || Array.isArray(calculate)) {
    errors.push(`字段 ${label} 的 calculate 必须是对象`);
    return;
  }
  for (const key of Object.keys(calculate)) {
    if (!CALCULATE_KEYS.includes(key)) {
      errors.push(`字段 ${label} 的 calculate 包含未允许的键 ${key}`);
    }
  }
  if (typeof calculate.expr !== 'string' || !calculate.expr.trim()) {
    errors.push(`字段 ${label} 的公式表达式不能为空`);
  } else {
    const message = validateFormulaExpression(calculate.expr);
    if (message) {
      errors.push(`字段 ${label} 的公式表达式非法：${message}`);
    }
  }
  if (calculate.strict !== undefined && typeof calculate.strict !== 'boolean') {
    errors.push(`字段 ${label} 的 calculate.strict 必须是布尔值`);
  }
}

function validateForbiddenDeep(
  value: any,
  field: string,
  errors: string[],
): void {
  if (!value || typeof value !== 'object') {
    return;
  }
  if (Array.isArray(value)) {
    value.forEach((item) => validateForbiddenDeep(item, field, errors));
    return;
  }
  for (const [key, child] of Object.entries(value)) {
    if (isForbidden(key)) {
      errors.push(`字段 ${field} 不允许使用 ${key} 属性`);
    }
    validateForbiddenDeep(child, field, errors);
  }
}

function isForbidden(key: string): boolean {
  const lower = key.toLowerCase();
  return FORBIDDEN_KEY_SET.has(lower) || lower.startsWith('on');
}
