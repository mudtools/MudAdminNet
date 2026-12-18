/** 设计器产物 ↔ 存储契约归一化：$required/effect/内部键/函数值只在保存前收敛一次。 */

import type { FormRuleSchema } from './types.js';

import {
  normalizeBillCodeProps,
  normalizeRemoteSelectProps,
  normalizeUploadProps,
} from './normalize-props.js';

const DESIGNER_INTERNAL_KEYS = new Set([
  '__fc__',
  '_fc_drag_tag',
  '_fc_id',
  '_fc_template',
  'component',
  'key',
  // 设计器给每个节点自动注入 name: 'ref_xxx'，存储契约只认 field
  'name',
  'slot',
]);

/**
 * 设计器产物 → 存储契约归一化（保存/发布前调用）。
 *
 * `$required` → `validate: [{ required: true, message }]`；`effect` 只取 `required`；
 * 设计器内部键与函数值直接丢弃；子表单 `props.rule` 递归归一化；
 * 危险键原样保留，交由校验器报错，不静默放行。
 */
export function normalizeFormRule(schema: FormRuleSchema): FormRuleSchema {
  return {
    ...schema,
    rule: (schema.rule ?? []).map(normalizeRuleNode),
  };
}

/** 存储契约 → 设计器规则（回填设计器时调用），必填还原成 `$required` 开关。 */
export function toDesignerRule(schema: FormRuleSchema): FormRuleSchema {
  return {
    ...schema,
    rule: (schema.rule ?? []).map(toDesignerRuleNode),
  };
}

function normalizeRuleNode(node: any): any {
  if (!node || typeof node !== 'object' || Array.isArray(node)) {
    return node;
  }

  const next: any = {};
  let required: any;
  let effect: any;
  for (const [key, value] of Object.entries(node)) {
    if (typeof value === 'function') {
      continue;
    }
    if (key === '$required') {
      required = value;
      continue;
    }
    if (key === 'effect') {
      effect = value;
      continue;
    }
    if (DESIGNER_INTERNAL_KEYS.has(key) || key.startsWith('_')) {
      continue;
    }
    next[key] =
      key === 'props'
        ? normalizeProps(value)
        : key === 'control'
          ? normalizeControl(value)
          : value;
  }

  const validate = normalizeValidateEntries(next.validate);
  if (validate.length > 0) {
    next.validate = validate;
  }

  const requiredRule =
    buildRequiredRule(required, next) ??
    buildRequiredRule(effect?.required, next);
  next.validate = mergeRequiredRule(validate, requiredRule);
  if (next.validate.length === 0) {
    delete next.validate;
  }

  if (next.type === 'datePicker' || next.type === 'timePicker') {
    const props = { ...(next.props ?? {}) };
    if (!props.valueFormat) {
      props.valueFormat =
        next.type === 'datePicker' ? 'YYYY-MM-DD' : 'HH:mm:ss';
    }
    next.props = props;
  }

  if (next.type === 'upload') {
    next.props = normalizeUploadProps(next.props);
  }
  if (next.type === 'remoteSelect') {
    next.props = normalizeRemoteSelectProps(next.props);
  }
  if (next.type === 'billCode') {
    next.props = normalizeBillCodeProps(next.props);
    // 必填对客户端无意义：取号发生在服务端提交之后，保留必填会误拦前端提交
    if (Array.isArray(next.validate)) {
      next.validate = next.validate.filter(
        (item: any) =>
          !(
            item &&
            typeof item === 'object' &&
            (item.required === true || item.mode === 'required')
          ),
      );
      if (next.validate.length === 0) {
        delete next.validate;
      }
    }
  }

  if (Array.isArray(next.children)) {
    next.children = next.children.map(normalizeRuleNode);
  }
  return next;
}

/** 声明式联动条目归一化：丢弃函数值，未知键原样保留交校验器报错。 */
function normalizeControl(value: any): any {
  if (!Array.isArray(value)) {
    return value;
  }
  return value.map((entry: any) => {
    if (!entry || typeof entry !== 'object' || Array.isArray(entry)) {
      return entry;
    }
    const next: any = {};
    for (const [key, item] of Object.entries(entry)) {
      if (typeof item === 'function') {
        continue;
      }
      next[key] = item;
    }
    return next;
  });
}

/** 控件属性归一化：丢弃函数值，子表单 props.rule 递归归一化。 */
function normalizeProps(props: any): any {
  if (!props || typeof props !== 'object' || Array.isArray(props)) {
    return props;
  }
  const next: any = {};
  for (const [key, value] of Object.entries(props)) {
    if (typeof value === 'function') {
      continue;
    }
    next[key] = value;
  }
  if (Array.isArray(next.rule)) {
    next.rule = next.rule.map(normalizeRuleNode);
  }
  return next;
}

function toDesignerRuleNode(node: any): any {
  if (!node || typeof node !== 'object' || Array.isArray(node)) {
    return node;
  }
  const next: any = { ...node };
  if (next.validate !== undefined && !Array.isArray(next.validate)) {
    return next;
  }
  const validate = Array.isArray(next.validate) ? [...next.validate] : [];
  const requiredRules = validate.filter(isRequiredRule);
  if (next.type !== 'billCode' && requiredRules.length > 0) {
    const message = requiredRules[0]?.message;
    next.$required =
      typeof message === 'string' && message.trim() ? message.trim() : true;
  }
  const remaining = validate.filter((item: any) => !isRequiredRule(item));
  if (remaining.length > 0) {
    next.validate = remaining;
  } else {
    delete next.validate;
  }
  if (Array.isArray(next.children)) {
    next.children = next.children.map(toDesignerRuleNode);
  }
  if (Array.isArray(next.props?.rule)) {
    next.props = {
      ...next.props,
      rule: next.props.rule.map(toDesignerRuleNode),
    };
  }
  return next;
}

export function isRequiredRule(item: any): boolean {
  return Boolean(
    item &&
    typeof item === 'object' &&
    !Array.isArray(item) &&
    (item.required === true || item.mode === 'required'),
  );
}

/** 必填只保留一条真值；设计器标记与字段权限都通过此入口合并。 */
export function mergeRequiredRule(
  validate: any[],
  requiredRule?: null | { message: string; required: true },
): any[] {
  const result = [...validate];
  const indexes = result.flatMap((item, index) =>
    isRequiredRule(item) ||
    (item && typeof item === 'object' && 'required' in item)
      ? [index]
      : [],
  );
  if (requiredRule) {
    if (indexes.length === 0) {
      result.unshift(requiredRule);
    } else {
      const [first] = indexes;
      // 已有必填条目自成口径（含自定义提示），只收敛真值与重复项
      if (first !== undefined) {
        result[first] = { ...result[first], required: true };
      }
      for (const index of indexes.slice(1).reverse()) {
        result.splice(index, 1);
      }
    }
    return result;
  }
  let found = false;
  return result.filter((item) => {
    if (!isRequiredRule(item)) {
      return true;
    }
    if (found) {
      return false;
    }
    found = true;
    return true;
  });
}

/** 校验规则条目归一化：设计器 mode 写法转存储键，notRequired 直接丢弃。 */
function normalizeValidateEntries(validate: any): any[] {
  if (!Array.isArray(validate)) {
    return [];
  }
  const result: any[] = [];
  for (const item of validate) {
    if (!item || typeof item !== 'object' || Array.isArray(item)) {
      result.push(item);
      continue;
    }
    const { mode, ...rest } = item;
    if (mode === 'notRequired') {
      continue;
    }
    if (mode === 'required') {
      result.push({ ...rest, required: true });
      continue;
    }
    if (mode === 'pattern' || mode === 'min' || mode === 'max') {
      result.push(rest);
      continue;
    }
    result.push(item);
  }
  return result;
}

/** 必填标记 → 校验规则（false/空视为非必填）。 */
function buildRequiredRule(
  required: any,
  node: any,
): null | { message: string; required: true } {
  if (
    required === undefined ||
    required === null ||
    required === false ||
    required === ''
  ) {
    return null;
  }
  const message = typeof required === 'string' ? required.trim() : '';
  const label =
    typeof node.title === 'string' && node.title.trim()
      ? node.title.trim()
      : typeof node.field === 'string'
        ? node.field
        : '';
  return { message: message || `请输入${label}`, required: true };
}
