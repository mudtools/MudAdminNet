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

import controlsManifest from './workflow-form-controls.json';

export const SCHEMA_VERSION = 1;
export const ENGINE = 'form-create';
export const MAX_BYTES = 256 * 1024;
export const MAX_DEPTH = 20;
export const MAX_NODES = 500;

/** 允许的控件/布局类型：取自共享清单（与后端 AllowedTypes 一致） */
export const ALLOWED_TYPES: readonly string[] = [
  ...new Set(
    controlsManifest.controls
      .filter((control) => control.open)
      .flatMap((control) => control.types),
  ),
];

/** 设计器面板裁剪：闭合项在 R0 隐藏（上传默认规则含 onSuccess 脚本串，R3 换受控组件） */
export const HIDDEN_DESIGNER_ITEMS: string[] = controlsManifest.controls
  .filter((control) => !control.open)
  .map((control) => control.menu);

const ALLOWED_KEYS = new Set([
  'children',
  'class',
  'className',
  'col',
  'control',
  'display',
  'field',
  'hidden',
  'id',
  'info',
  'native',
  'options',
  'prefix',
  'props',
  'style',
  'suffix',
  'title',
  'type',
  'validate',
  'value',
  'wrap',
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

export type FieldPermission = 'editable' | 'hidden' | 'readonly' | 'required';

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

/** 设计器/引擎内部键：归一化时直接丢弃，不进存储契约 */
const DESIGNER_INTERNAL_KEYS = new Set([
  '__fc__',
  '_fc_drag_tag',
  '_fc_id',
  '_fc_template',
  'component',
  'key',
  // 设计器给每个节点自动注入 name: 'ref_xxx' 作为组件唯一标识，存储契约只认 field
  'name',
  'slot',
]);

/**
 * 设计器产物 → 存储契约归一化（保存/发布前调用）。
 *
 * form-create 设计器把必填写在 `$required`（false / true / 提示文案），把远程数据源与联动写在
 * `effect`，两者都不是本系统的存储契约键，直接落库会被白名单校验拒绝（如
 * “字段 xxx 包含未允许的键 $required”）。归一化规则：
 * - `$required` → `validate: [{ required: true, message }]`（后端必填校验与运行时渲染都按此判定）；
 * - `effect` 只取 `required`，其余（fetch/linkage 等远程数据源与联动）本期不支持，直接丢弃；
 * - 设计器内部键（`_fc_*`、`__fc__`、`key`、`name`、`component`、`slot`）丢弃；
 * - 危险键（hook / computed / on 开头的事件键 / html / raw / script 等）原样保留，
 *   交由校验器报错，不静默放行。
 */
export function normalizeFormRule(schema: FormRuleSchema): FormRuleSchema {
  return {
    ...schema,
    rule: (schema.rule ?? []).map(normalizeRuleNode),
  };
}

/**
 * 存储契约 → 设计器规则（回填设计器时调用）。
 *
 * 把 `validate` 中的必填规则还原成设计器的 `$required` 开关，
 * 避免设计器面板同时出现“必填开关”和“必填校验规则”两条重复配置。
 */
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

  // 只保留契约内的键：引擎键（$required/effect）与设计器内部键在这里就地归一化/剔除
  const next: any = {};
  let required: any;
  let effect: any;
  for (const [key, value] of Object.entries(node)) {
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
    next[key] = value;
  }

  const validate = normalizeValidateEntries(next.validate);
  if (validate.length > 0) {
    next.validate = validate;
  }

  const requiredRule =
    buildRequiredRule(required, next) ??
    buildRequiredRule(effect?.required, next);
  if (requiredRule) {
    const index = validate.findIndex(
      (item: any) => item && typeof item === 'object' && 'required' in item,
    );
    if (index >= 0) {
      // 已有必填规则时保留原有文案，只补齐缺失项，不重复追加
      const merged: any = {
        ...requiredRule,
        ...validate[index],
        required: true,
      };
      if (!merged.message) {
        merged.message = requiredRule.message;
      }
      validate[index] = merged;
    } else {
      validate.unshift(requiredRule);
    }
    next.validate = validate;
  }

  // 日期/时间统一以字符串提交：设计器面板默认不带 valueFormat，运行时会产出 dayjs 对象
  if (next.type === 'datePicker' || next.type === 'timePicker') {
    const props = { ...(next.props ?? {}) };
    if (!props.valueFormat) {
      props.valueFormat =
        next.type === 'datePicker' ? 'YYYY-MM-DD' : 'HH:mm:ss';
    }
    next.props = props;
  }

  if (Array.isArray(next.children)) {
    next.children = next.children.map(normalizeRuleNode);
  }
  return next;
}

function toDesignerRuleNode(node: any): any {
  if (!node || typeof node !== 'object' || Array.isArray(node)) {
    return node;
  }
  const next: any = { ...node };
  const validate = Array.isArray(next.validate) ? [...next.validate] : [];
  const index = validate.findIndex(
    (item: any) => item && typeof item === 'object' && item.required === true,
  );
  if (index >= 0) {
    const rule = validate[index];
    validate.splice(index, 1);
    next.$required =
      typeof rule.message === 'string' && rule.message.trim()
        ? rule.message.trim()
        : true;
    if (validate.length > 0) {
      next.validate = validate;
    } else {
      delete next.validate;
    }
  }
  if (Array.isArray(next.children)) {
    next.children = next.children.map(toDesignerRuleNode);
  }
  return next;
}

/**
 * 校验规则条目归一化：设计器「校验规则」面板用 `mode` 描述规则（如 `mode: 'required'`），
 * 后端必填判定只认 `required: true`，这里补齐该标记，保证前后端与运行时口径一致。
 */
function normalizeValidateEntries(validate: any): any[] {
  if (!Array.isArray(validate)) {
    return [];
  }
  return validate.map((item: any) => {
    if (
      item &&
      typeof item === 'object' &&
      item.mode === 'required' &&
      !('required' in item)
    ) {
      return { ...item, required: true };
    }
    return item;
  });
}

/** 必填标记 → 校验规则（false/空视为非必填） */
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

/**
 * 校验包装结构，返回错误文案列表（空数组表示通过）
 */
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
 * 应用字段权限（键为 parent.child 路径，与 extractFormFields 一致）：
 * hidden → display=false；readonly → props.disabled=true；required → 追加必填校验。
 * 返回新对象，不修改原始 rule。
 */
export function applyFieldPermissions(
  schema: FormRuleSchema,
  permissions?: null | Record<string, FieldPermission | string>,
): FormRuleSchema {
  if (!permissions || Object.keys(permissions).length === 0) {
    return schema;
  }
  const cloneNode = (node: any, parent?: string): any => {
    if (!node || typeof node !== 'object') {
      return node;
    }
    const next = { ...node };
    const path =
      typeof node.field === 'string'
        ? parent
          ? `${parent}.${node.field}`
          : node.field
        : undefined;
    if (path) {
      const mode = permissions[path];
      if (mode === 'hidden') {
        next.display = false;
      } else if (mode === 'readonly') {
        next.props = { ...(node.props ?? {}), disabled: true };
      } else if (mode === 'required') {
        const validate = Array.isArray(node.validate) ? node.validate : [];
        next.validate = [
          ...validate,
          { required: true, message: `请填写${node.title ?? node.field}` },
        ];
      }
    }
    if (Array.isArray(node.children)) {
      const childParent =
        typeof node.field === 'string' ? (path ?? node.field) : parent;
      next.children = node.children.map((child: any) =>
        cloneNode(child, childParent),
      );
    }
    return next;
  };
  return {
    ...schema,
    rule: (schema.rule ?? []).map((node: any) => cloneNode(node)),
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
    // 展示型控件（aDivider 等）的 children 允许纯文本
    if (
      typeof node === 'string' ||
      typeof node === 'number' ||
      typeof node === 'boolean'
    ) {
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
