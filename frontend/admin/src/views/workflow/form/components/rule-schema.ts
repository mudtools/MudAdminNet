/**
 * 表单 rule JSON 工具：解析/包装/校验/字段提取/字段权限应用。
 *
 * 与后端 RuoYi.Modules.Workflow/Application/WorkflowFormRuleValidator.cs 保持同一契约：
 * - 包装：{ schemaVersion: 1, engine: 'form-create', engineVersion, rule, option }
 * - 允许控件类型与后端白名单一致
 * - 禁止函数/脚本/DOM 注入键，渲染器只注册白名单组件
 *
 * 设计器保存、JSON 模式、运行时渲染共用本模块；任何一方不得绕过校验直接落库。
 */

export const SCHEMA_VERSION = 1;
export const ENGINE = 'form-create';
export const MAX_BYTES = 256 * 1024;
export const MAX_DEPTH = 20;
export const MAX_NODES = 500;

/** 允许的控件/布局类型（与后端 AllowedTypes 一致） */
export const ALLOWED_TYPES = [
  'input',
  'inputNumber',
  'textarea',
  'select',
  'radio',
  'checkbox',
  'date',
  'dateRange',
  'upload',
  'switch',
  'subForm',
  'group',
  'div',
  'row',
  'col',
  'space',
  'title',
  'divider',
] as const;

const ALLOWED_KEYS = new Set([
  'children',
  'className',
  'col',
  'control',
  'display',
  'field',
  'hidden',
  'info',
  'options',
  'prefix',
  'props',
  'style',
  'suffix',
  'title',
  'type',
  'validate',
  'value',
]);

const FORBIDDEN_KEYS = new Set([
  'computed',
  'dangerouslysetinnerhtml',
  'emit',
  'hook',
  'html',
  'iframe',
  'innerhtml',
  'raw',
  'script',
  'update',
  'v-html',
]);

const FIELD_PATTERN = /^[A-Za-z_]\w{0,63}$/;

export interface FormRuleSchema {
  schemaVersion: number;
  engine: string;
  engineVersion: string;
  rule: any[];
  option: Record<string, any>;
}

export interface FormFieldMeta {
  field: string;
  title: string;
  type: string;
  path: string;
}

export type FieldPermission = 'editable' | 'hidden' | 'readonly';

/** 空表单包装（新建表单时使用） */
export function emptyFormRule(engineVersion = '3.3.6'): FormRuleSchema {
  return {
    schemaVersion: SCHEMA_VERSION,
    engine: ENGINE,
    engineVersion,
    rule: [],
    option: {},
  };
}

/** 解析后端存储的包装 JSON；非法时抛出带中文文案的错误 */
export function parseFormRule(content?: null | string): FormRuleSchema {
  if (!content) {
    return emptyFormRule();
  }
  let parsed: any;
  try {
    parsed = JSON.parse(content);
  } catch {
    throw new Error('表单内容不是合法 JSON');
  }
  if (!parsed || typeof parsed !== 'object' || !Array.isArray(parsed.rule)) {
    throw new Error('表单内容缺少 rule 数组');
  }
  return {
    schemaVersion: Number(parsed.schemaVersion ?? SCHEMA_VERSION),
    engine: String(parsed.engine ?? ENGINE),
    engineVersion: String(parsed.engineVersion ?? '3.3.6'),
    rule: parsed.rule,
    option:
      parsed.option && typeof parsed.option === 'object' ? parsed.option : {},
  };
}

/** 序列化包装 JSON（设计器保存 / JSON 模式） */
export function stringifyFormRule(schema: FormRuleSchema): string {
  return JSON.stringify({
    schemaVersion: SCHEMA_VERSION,
    engine: ENGINE,
    engineVersion: schema.engineVersion || '3.3.6',
    rule: schema.rule ?? [],
    option: schema.option ?? {},
  });
}

/** 校验包装结构，返回错误文案列表（空数组表示通过） */
export function validateFormRule(schema: FormRuleSchema): string[] {
  const errors: string[] = [];
  if (schema.schemaVersion !== SCHEMA_VERSION) {
    errors.push(`表单内容 schemaVersion 必须为 ${SCHEMA_VERSION}`);
  }
  if (schema.engine !== ENGINE) {
    errors.push(`表单内容 engine 必须为 ${ENGINE}`);
  }
  if (!Array.isArray(schema.rule)) {
    errors.push('表单内容 rule 必须是数组');
    return errors;
  }
  if (new Blob([stringifyFormRule(schema)]).size > MAX_BYTES) {
    errors.push(`表单内容超过 ${MAX_BYTES / 1024}KB 限制`);
  }
  let count = 0;
  validateNodes(
    schema.rule,
    1,
    errors,
    () => count,
    () => count++,
  );
  return errors;
}

/** 提取字段元数据（递归 children，路径用 parent.child） */
export function extractFormFields(schema: FormRuleSchema): FormFieldMeta[] {
  const result: FormFieldMeta[] = [];
  const walk = (nodes: any[], parent?: string) => {
    if (!Array.isArray(nodes)) {
      return;
    }
    for (const node of nodes) {
      if (!node || typeof node !== 'object') {
        continue;
      }
      if (typeof node.field === 'string') {
        result.push({
          field: node.field,
          title: typeof node.title === 'string' ? node.title : node.field,
          type: typeof node.type === 'string' ? node.type : 'input',
          path: parent ? `${parent}.${node.field}` : node.field,
        });
      }
      if (Array.isArray(node.children)) {
        walk(
          node.children,
          typeof node.field === 'string' ? node.field : parent,
        );
      }
    }
  };
  walk(schema.rule ?? []);
  return result;
}

/**
 * 应用字段权限：hidden → display=false；readonly → props.disabled=true。
 * 返回新对象，不修改原始 rule。
 */
export function applyFieldPermissions(
  schema: FormRuleSchema,
  permissions?: null | Record<string, FieldPermission | string>,
): FormRuleSchema {
  if (!permissions || Object.keys(permissions).length === 0) {
    return schema;
  }
  const cloneNode = (node: any): any => {
    if (!node || typeof node !== 'object') {
      return node;
    }
    const next = { ...node };
    if (typeof node.field === 'string') {
      const mode = permissions[node.field];
      if (mode === 'hidden') {
        next.display = false;
      } else if (mode === 'readonly') {
        next.props = { ...(node.props ?? {}), disabled: true };
      }
    }
    if (Array.isArray(node.children)) {
      next.children = node.children.map(cloneNode);
    }
    return next;
  };
  return {
    ...schema,
    rule: (schema.rule ?? []).map(cloneNode),
  };
}

/** 从提交数据中剥离 hidden 字段（前端第一道，后端仍会再剥离） */
export function stripHiddenFields(
  data: Record<string, any>,
  permissions?: null | Record<string, FieldPermission | string>,
): Record<string, any> {
  if (!permissions) {
    return data;
  }
  const result: Record<string, any> = {};
  for (const [key, value] of Object.entries(data ?? {})) {
    if (permissions[key] !== 'hidden') {
      result[key] = value;
    }
  }
  return result;
}

function validateNodes(
  nodes: any[],
  depth: number,
  errors: string[],
  _getCount: () => number,
  increment: () => void,
) {
  if (depth > MAX_DEPTH) {
    errors.push(`表单嵌套层级超过 ${MAX_DEPTH} 层限制`);
    return;
  }
  const fields = new Set<string>();
  for (const node of nodes) {
    increment();
    if (_getCount() > MAX_NODES) {
      errors.push(`表单控件数量超过 ${MAX_NODES} 个限制`);
      return;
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
    for (const key of Object.keys(node)) {
      if (isForbidden(key)) {
        errors.push(`字段 ${node.field ?? node.type} 不允许使用 ${key} 属性`);
      } else if (key === 'props') {
        validateForbiddenDeep(node.props, node.field ?? node.type, errors);
      } else if (
        !['control', 'info', 'validate'].includes(key) &&
        !ALLOWED_KEYS.has(key)
      ) {
        errors.push(`字段 ${node.field ?? node.type} 包含未允许的键 ${key}`);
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
    if (Array.isArray(node.children)) {
      validateNodes(node.children, depth + 1, errors, _getCount, increment);
    }
  }
}

function validateForbiddenDeep(value: any, field: string, errors: string[]) {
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
  return (
    FORBIDDEN_KEYS.has(key.toLowerCase()) || key.toLowerCase().startsWith('on')
  );
}
