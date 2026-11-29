/**
 * 表单 rule JSON 工具：解析/包装/校验/字段提取/字段权限应用。
 *
 * 与后端 MudAdmin.Modules.Workflow/Application/WorkflowFormRuleValidator.cs 保持同一契约：
 * - 包装：{ schemaVersion: 1, engine: 'form-create', engineVersion, rule, option }
 * - 允许控件类型与后端白名单一致
 * - 禁止函数/脚本/DOM 注入键，渲染器只注册白名单组件
 *
 * 设计器保存、JSON 模式、运行时渲染共用本模块；任何一方不得绕过校验直接落库。
 */

import type { WorkflowFieldDescriptor } from '@mud/workflow/core';

import {
  CALCULATE_KEYS,
  collectFormulaDefinitions,
  workflowFormControls as controlsManifest,
  deriveFieldDescriptor,
  validateFormulaExpression,
} from '@mud/workflow/core';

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

/**
 * 设计器面板裁剪：闭合项隐藏；designerHidden 项保存放行但内置面板项隐藏
 * （附件上传由受控拖拽项提供，内置 upload 项默认规则含脚本串，不能暴露）。
 */
export const HIDDEN_DESIGNER_ITEMS: string[] = controlsManifest.controls
  .filter(
    (control) =>
      !control.open || (control as { designerHidden?: boolean }).designerHidden,
  )
  .map((control) => control.menu);

/** 声明式联动词表（与后端 WorkflowFormRuleValidator 及共享清单 control 段一致） */
interface ControlManifest {
  conditions?: string[];
  keys?: string[];
  methods?: string[];
}
const controlManifest = (controlsManifest as { control?: ControlManifest })
  .control;

export const CONTROL_KEYS: readonly string[] = controlManifest?.keys ?? [
  'condition',
  'method',
  'rule',
  'value',
];
export const CONTROL_METHODS: readonly string[] = controlManifest?.methods ?? [
  'disabled',
  'display',
  'required',
];
export const CONTROL_CONDITIONS: readonly string[] =
  controlManifest?.conditions ?? [
    '==',
    '!=',
    '>',
    '>=',
    '<',
    '<=',
    'in',
    'notIn',
    'empty',
    'notEmpty',
  ];

/** 字段校验词表（与后端 WorkflowFormRuleValidator 及共享清单 validate 段一致） */
interface ValidateManifest {
  keys?: string[];
  modes?: string[];
  triggers?: string[];
  types?: string[];
}
const validateManifest = (controlsManifest as { validate?: ValidateManifest })
  .validate;

export const VALIDATE_KEYS: readonly string[] = validateManifest?.keys ?? [
  'required',
  'pattern',
  'min',
  'max',
  'message',
  'trigger',
  'type',
  'mode',
  'adapter',
];
export const VALIDATE_MODES: readonly string[] = validateManifest?.modes ?? [
  'required',
  'notRequired',
  'pattern',
  'min',
  'max',
];
export const VALIDATE_TYPES: readonly string[] = validateManifest?.types ?? [
  'string',
  'number',
  'integer',
  'float',
  'boolean',
  'array',
];
export const VALIDATE_TRIGGERS: readonly string[] =
  validateManifest?.triggers ?? ['blur', 'change', 'submit'];

/** 单据编号控件属性白名单（与后端 BillCodePropKeys 及共享清单 billCode 段一致） */
interface BillCodeManifest {
  keys?: string[];
}
const billCodeManifest = (controlsManifest as { billCode?: BillCodeManifest })
  .billCode;
export const BILL_CODE_PROP_KEYS: readonly string[] =
  billCodeManifest?.keys ?? ['disabled', 'placeholder', 'ruleCode'];

/** 单据编号规则编码格式（与系统域编码规则校验一致） */
const BILL_RULE_CODE_PATTERN = /^[A-Za-z][A-Za-z0-9_]{2,63}$/;

/** 正则长度上限与后端一致 */
const MAX_PATTERN_LENGTH = 512;

const ALLOWED_KEYS = new Set([
  'calculate',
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

/** 子表单/分组：子规则存放在 props.rule（form-create 运行时组件契约） */
const SUBFORM_TYPES = new Set(['group', 'subForm']);

/** 不支持公式计算的目标类型（与后端 NonCalculableTypes 一致） */
const NON_CALCULABLE_TYPES = new Set([
  'aAlert',
  'aDivider',
  'checkbox',
  'col',
  'div',
  'fcRow',
  'fcTitle',
  'group',
  'slider',
  'subForm',
  'upload',
]);

/** 取子表单子规则（props.rule），非数组返回 undefined */
function subRulesOf(node: any): any[] | undefined {
  const rules = node?.props?.rule;
  return Array.isArray(rules) ? rules : undefined;
}

export interface FormRuleSchema {
  schemaVersion: number;
  engine: string;
  engineVersion: string;
  rule: any[];
  option: Record<string, any>;
}

/** 字段提取统一返回工作流描述符，不再降级为字段名字符串。 */
export type FormFieldMeta = WorkflowFieldDescriptor;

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
  if (!parsed || typeof parsed !== 'object' || Array.isArray(parsed)) {
    throw new Error('表单内容必须是 JSON 对象');
  }
  if (parsed.schemaVersion !== SCHEMA_VERSION) {
    throw new Error(`表单内容 schemaVersion 必须为 ${SCHEMA_VERSION}`);
  }
  if (parsed.engine !== ENGINE) {
    throw new Error(`表单内容 engine 必须为 ${ENGINE}`);
  }
  if (!Array.isArray(parsed.rule)) {
    throw new Error('表单内容缺少 rule 数组');
  }
  if (
    parsed.engineVersion !== undefined &&
    typeof parsed.engineVersion !== 'string'
  ) {
    throw new Error('表单内容 engineVersion 必须是字符串');
  }
  if (
    parsed.option !== undefined &&
    (!parsed.option ||
      typeof parsed.option !== 'object' ||
      Array.isArray(parsed.option))
  ) {
    throw new Error('表单内容 option 必须是对象');
  }
  return {
    schemaVersion: parsed.schemaVersion,
    engine: parsed.engine,
    engineVersion: parsed.engineVersion ?? '3.3.6',
    rule: parsed.rule,
    option: parsed.option ?? {},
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
 * - 子表单/分组的 `props.rule` 子规则递归归一化（存储与运行时契约均为 props.rule）；
 * - 函数值（设计器 FnInput 面板产物）无法序列化，直接丢弃；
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

  // 只保留契约内的键：引擎键（$required/effect）与设计器内部键在这里就地归一化/剔除；
  // 函数值（设计器 FnInput 面板产物）无法序列化，直接丢弃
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

  // 日期/时间统一以字符串提交：设计器面板默认不带 valueFormat，运行时会产出 dayjs 对象
  if (next.type === 'datePicker' || next.type === 'timePicker') {
    const props = { ...(next.props ?? {}) };
    if (!props.valueFormat) {
      props.valueFormat =
        next.type === 'datePicker' ? 'YYYY-MM-DD' : 'HH:mm:ss';
    }
    next.props = props;
  }

  // 附件上传只保留受控属性：action/onSuccess 等脚本与远程地址无论来源一律不入库
  if (next.type === 'upload') {
    next.props = normalizeUploadProps(next.props);
  }

  // 远程选择只保留受控属性：sourceKey 是后台登记键，URL/请求头一律不入库
  if (next.type === 'remoteSelect') {
    next.props = normalizeRemoteSelectProps(next.props);
  }

  // 单据编号只保留受控属性：编号由服务端生成并覆盖，客户端配置不参与取号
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

/**
 * 声明式联动条目归一化：只丢弃函数值（设计器 handle 回调无法序列化），
 * 未知键原样保留交由校验器报错；只认可 value/rule/method/condition。
 */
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

/** 附件上传属性白名单（与运行期 UploadField 及后端校验一致） */
const UPLOAD_PROP_KEYS = new Set([
  'accept',
  'disabled',
  'maxCount',
  'multiple',
  'placeholder',
]);

function normalizeUploadProps(props: any): Record<string, any> {
  const source =
    props && typeof props === 'object' && !Array.isArray(props) ? props : {};
  const maxCount = Number(source.maxCount);
  const next: Record<string, any> = {
    multiple: source.multiple !== false,
    maxCount: Number.isInteger(maxCount)
      ? Math.min(Math.max(maxCount, 1), 20)
      : 5,
    accept:
      typeof source.accept === 'string' ? source.accept.slice(0, 200) : '',
    disabled: source.disabled === true,
  };
  if (typeof source.placeholder === 'string' && source.placeholder.trim()) {
    next.placeholder = source.placeholder.slice(0, 100);
  }
  return next;
}

/** 远程选择属性白名单（与运行期 RemoteSelect 及后端校验一致） */
const REMOTE_SELECT_PROP_KEYS = new Set([
  'clearable',
  'disabled',
  'placeholder',
  'sourceKey',
]);

const REMOTE_SOURCE_KEY_PATTERN = /^[A-Za-z][A-Za-z0-9_-]{0,63}$/;

function normalizeRemoteSelectProps(props: any): Record<string, any> {
  const source =
    props && typeof props === 'object' && !Array.isArray(props) ? props : {};
  const next: Record<string, any> = {
    sourceKey:
      typeof source.sourceKey === 'string' ? source.sourceKey.trim() : '',
    clearable: source.clearable !== false,
    disabled: source.disabled === true,
  };
  if (typeof source.placeholder === 'string' && source.placeholder.trim()) {
    next.placeholder = source.placeholder.slice(0, 100);
  }
  return next;
}

/** 单据编号属性归一化：只保留 ruleCode/placeholder/disabled，规则编码草稿可空 */
function normalizeBillCodeProps(props: any): Record<string, any> {
  const source =
    props && typeof props === 'object' && !Array.isArray(props) ? props : {};
  const next: Record<string, any> = {
    ruleCode: typeof source.ruleCode === 'string' ? source.ruleCode.trim() : '',
    disabled: source.disabled === true,
  };
  if (typeof source.placeholder === 'string' && source.placeholder.trim()) {
    next.placeholder = source.placeholder.trim().slice(0, 100);
  }
  return next;
}

/** 控件属性归一化：丢弃函数值，子表单 props.rule 递归归一化 */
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

function isRequiredRule(item: any): boolean {
  return Boolean(
    item &&
    typeof item === 'object' &&
    !Array.isArray(item) &&
    (item.required === true || item.mode === 'required'),
  );
}

/** 必填只保留一条真值；设计器标记与字段权限都通过此入口合并。 */
function mergeRequiredRule(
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
      // 已有必填条目自成口径（含自定义提示），只收敛真值与重复项，不再注入默认提示。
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

/**
 * 校验规则条目归一化：设计器「校验规则」面板用 `mode` 描述规则（required/pattern/min/max），
 * 存储契约统一为对应键（`required: true` 等），保证前后端与运行时口径一致；
 * 非必填是设计器的无操作项，直接丢弃；未登记 mode 原样保留交给校验器报错。
 */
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
  validateCalculationGraph(schema.rule, errors);
  validateControlGraph(schema.rule, errors);
  return errors;
}

/**
 * 字段校验规则求值（pattern/min/max，口径与后端 ApplyValidationRules 一致）：
 * pattern 只作用于文本；min/max 对数字按数值、文本按长度、数组按元素数；
 * 空值跳过（必填由 required 处理）。用于双端共享用例集对照，运行期仍由 form-create 校验。
 */
export function evaluateValidation(
  validate: any,
  value: unknown,
): { message?: string; valid: boolean } {
  if (!Array.isArray(validate) || isEmptyValidationValue(value)) {
    return { valid: true };
  }
  for (const entry of validate) {
    if (!entry || typeof entry !== 'object' || Array.isArray(entry)) {
      continue;
    }
    const message =
      typeof entry.message === 'string' && entry.message.trim()
        ? entry.message
        : undefined;
    if (typeof entry.pattern === 'string' && typeof value === 'string') {
      let matched = true;
      try {
        matched = new RegExp(entry.pattern).test(value);
      } catch {
        // 非法正则在保存期已被拒绝，运行期不做二次拦截
      }
      if (!matched) {
        return { valid: false, message: message ?? '格式不正确' };
      }
    }
    const measure = measureValidationValue(value);
    if (measure === undefined) {
      continue;
    }
    if (typeof entry.min === 'number' && measure < entry.min) {
      return { valid: false, message: message ?? `不能小于 ${entry.min}` };
    }
    if (typeof entry.max === 'number' && measure > entry.max) {
      return { valid: false, message: message ?? `不能大于 ${entry.max}` };
    }
  }
  return { valid: true };
}

function isEmptyValidationValue(value: unknown): boolean {
  if (value === null || value === undefined) {
    return true;
  }
  if (typeof value === 'string') {
    return value.trim().length === 0;
  }
  return Array.isArray(value) && value.length === 0;
}

function measureValidationValue(value: unknown): number | undefined {
  if (typeof value === 'number') {
    return Number.isFinite(value) ? value : undefined;
  }
  if (typeof value === 'string') {
    return value.length > 0 ? value.length : undefined;
  }
  if (Array.isArray(value)) {
    return value.length > 0 ? value.length : undefined;
  }
  return undefined;
}

/** 提取字段元数据（递归 children 与子表单 props.rule，路径用 parent.child） */
export function extractFormFields(schema: FormRuleSchema): FormFieldMeta[] {
  const result: FormFieldMeta[] = [];
  const walk = (nodes: any[], parent?: string, insideSubForm = false) => {
    if (!Array.isArray(nodes)) {
      return;
    }
    for (const node of nodes) {
      if (!node || typeof node !== 'object' || Array.isArray(node)) {
        continue;
      }
      const path =
        typeof node.field === 'string'
          ? parent
            ? `${parent}.${node.field}`
            : node.field
          : parent;
      if (typeof node.field === 'string') {
        result.push(
          deriveFieldDescriptor(
            {
              field: node.field,
              options: node.options,
              path,
              props:
                node.props &&
                typeof node.props === 'object' &&
                !Array.isArray(node.props)
                  ? node.props
                  : {},
              title: typeof node.title === 'string' ? node.title : node.field,
              type: typeof node.type === 'string' ? node.type : 'input',
            },
            { insideSubForm },
          ),
        );
      }
      // 布局容器的 children 与子表单的 props.rule 都继承当前累积路径
      if (Array.isArray(node.children)) {
        walk(node.children, path, insideSubForm);
      }
      const subRules = subRulesOf(node);
      if (subRules) {
        walk(subRules, path, true);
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
        next.validate = mergeRequiredRule(validate, {
          message: `请填写${node.title ?? node.field}`,
          required: true,
        });
      }
    }
    const childParent =
      typeof node.field === 'string' ? (path ?? node.field) : parent;
    if (Array.isArray(node.children)) {
      next.children = node.children.map((child: any) =>
        cloneNode(child, childParent),
      );
    }
    const subRules = subRulesOf(node);
    if (subRules) {
      next.props = {
        ...(node.props ?? {}),
        rule: subRules.map((child: any) => cloneNode(child, childParent)),
      };
    }
    return next;
  };
  return {
    ...schema,
    rule: (schema.rule ?? []).map((node: any) => cloneNode(node)),
  };
}

/**
 * 从提交数据中剥离 hidden 字段（前端第一道，后端仍会再剥离）。
 * 键为 parent.child 路径；子表单数组按行剥离，不消耗路径段。
 */
export function stripHiddenFields(
  data: Record<string, any>,
  permissions?: null | Record<string, FieldPermission | string>,
): Record<string, any> {
  if (!permissions) {
    return data;
  }
  const result = cloneJson(data ?? {});
  for (const [path, mode] of Object.entries(permissions)) {
    if (mode === 'hidden') {
      removeByPath(result, path.split('.'), 0);
    }
  }
  return result;
}

/** 仅深拷贝数组/普通对象，保留标量（含 undefined）原值 */
function cloneJson(value: any): any {
  if (Array.isArray(value)) {
    return value.map(cloneJson);
  }
  if (value && typeof value === 'object') {
    const result: Record<string, any> = {};
    for (const [key, child] of Object.entries(value)) {
      result[key] = cloneJson(child);
    }
    return result;
  }
  return value;
}

function removeByPath(container: any, segments: string[], index: number): void {
  if (index >= segments.length || !container || typeof container !== 'object') {
    return;
  }
  if (Array.isArray(container)) {
    container.forEach((item) => removeByPath(item, segments, index));
    return;
  }
  const key = segments[index];
  if (key === undefined) {
    return;
  }
  if (index === segments.length - 1) {
    Reflect.deleteProperty(container, key);
    return;
  }
  removeByPath(container[key], segments, index + 1);
}

function validateNodes(
  nodes: any[],
  depth: number,
  errors: string[],
  _getCount: () => number,
  increment: () => void,
  allowPrimitives = true,
  allowCalculate = true,
  insideSubForm = false,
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
    const subRules = subRulesOf(node);
    if (isSubForm) {
      if (node.children !== undefined) {
        errors.push(`字段 ${label} 的子规则必须放在 props.rule`);
      }
      if (typeof node.field !== 'string') {
        errors.push(`字段 ${label} 缺少 field`);
      }
      if (node.props?.rule !== undefined && !subRules) {
        errors.push(`字段 ${label} 的 props.rule 必须是数组`);
      }
    } else if (node.props?.rule !== undefined) {
      errors.push(`字段 ${label} 不允许在 props 中定义 rule`);
    }
    if (node.type === 'upload') {
      if (node.children !== undefined) {
        errors.push(`字段 ${label} 是附件控件，不能包含子节点`);
      }
      if (
        node.props &&
        typeof node.props === 'object' &&
        !Array.isArray(node.props)
      ) {
        for (const key of Object.keys(node.props)) {
          if (!UPLOAD_PROP_KEYS.has(key)) {
            errors.push(`字段 ${label} 的附件属性 ${key} 不允许`);
          }
        }
      }
    }
    if (node.type === 'remoteSelect') {
      if (
        !node.props ||
        typeof node.props !== 'object' ||
        Array.isArray(node.props)
      ) {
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
      if (
        node.props &&
        typeof node.props === 'object' &&
        !Array.isArray(node.props)
      ) {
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
        !ALLOWED_KEYS.has(key)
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
      validateValidate(node.validate, label, errors);
    }
    if (Array.isArray(node.children)) {
      validateNodes(
        node.children,
        depth + 1,
        errors,
        _getCount,
        increment,
        true,
        allowCalculate,
        insideSubForm,
      );
    }
    if (isSubForm && subRules) {
      validateNodes(
        subRules,
        depth + 1,
        errors,
        _getCount,
        increment,
        false,
        false,
        true,
      );
    }
  }
}

/**
 * 公式配置形状校验：只允许共享词表内的 expr/strict；
 * 表达式走与后端相同的语法子集（不支持 Bean 调用）。
 */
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

/** 公式引用与循环校验（根层字段；布局容器 children 同层展开） */
function validateCalculationGraph(nodes: any[], errors: string[]) {
  const fields = new Set<string>();
  const collectFields = (items: any[]) => {
    for (const node of Array.isArray(items) ? items : []) {
      if (!node || typeof node !== 'object') {
        continue;
      }
      if (Array.isArray(node.children)) {
        collectFields(node.children);
      }
      if (typeof node.field === 'string') {
        fields.add(node.field);
      }
    }
  };
  collectFields(nodes);

  const definitions = collectFormulaDefinitions(nodes);
  if (definitions.length === 0) {
    return;
  }
  const byField = new Map(definitions.map((item) => [item.field, item]));
  for (const definition of definitions) {
    for (const reference of definition.references) {
      if (reference === definition.field) {
        errors.push(`字段 ${definition.field} 的公式不能引用自身`);
      } else if (!fields.has(reference)) {
        errors.push(
          `字段 ${definition.field} 的公式引用了不存在的字段 ${reference}`,
        );
      }
    }
  }

  const visiting = new Set<string>();
  const visited = new Set<string>();
  const visit = (field: string) => {
    const definition = byField.get(field);
    if (!definition || visited.has(field)) {
      return;
    }
    if (visiting.has(field)) {
      errors.push(`字段 ${field} 的公式存在循环引用`);
      return;
    }
    visiting.add(field);
    for (const reference of definition.references) {
      visit(reference);
    }
    visiting.delete(field);
    visited.add(field);
  };
  definitions.forEach((definition) => visit(definition.field));
}

/** 联动目标按同一数据作用域校验：布局 children 展开，子表 props.rule 独立成层 */
function validateControlGraph(nodes: any[], errors: string[]) {
  const scopeNodes: any[] = [];
  const fields = new Set<string>();
  const collectScope = (items: any[]) => {
    for (const node of Array.isArray(items) ? items : []) {
      if (!node || typeof node !== 'object' || Array.isArray(node)) {
        continue;
      }
      scopeNodes.push(node);
      if (typeof node.field === 'string') {
        fields.add(node.field);
      }
      if (Array.isArray(node.children)) {
        collectScope(node.children);
      }
    }
  };
  collectScope(nodes);
  for (const node of scopeNodes) {
    if (node.control !== undefined) {
      validateControl(node.control, node.field ?? node.type, errors, fields);
    }
    const subRules = subRulesOf(node);
    if (subRules) {
      validateControlGraph(subRules, errors);
    }
  }
}

/**
 * 声明式联动形状校验：条目仅允许共享词表内的 value/rule/method/condition，
 * 目标字段为非空字段名数组；handle/prepend/child 等运行期回调一律报错。
 */
function validateControl(
  control: any,
  label: string,
  errors: string[],
  fields: Set<string>,
) {
  if (!Array.isArray(control)) {
    errors.push(`字段 ${label} 的 control 必须是数组`);
    return;
  }
  for (const entry of control) {
    if (!entry || typeof entry !== 'object' || Array.isArray(entry)) {
      errors.push(`字段 ${label} 的 control 条目必须是对象`);
      continue;
    }
    for (const key of Object.keys(entry)) {
      if (!CONTROL_KEYS.includes(key)) {
        errors.push(`字段 ${label} 的 control 条目包含未允许的键 ${key}`);
      }
    }
    if (!Array.isArray(entry.rule) || entry.rule.length === 0) {
      errors.push(`字段 ${label} 的 control 条目 rule 必须是非空字段数组`);
    } else {
      const targets = new Set<string>();
      for (const target of entry.rule) {
        if (typeof target !== 'string' || !FIELD_PATTERN.test(target)) {
          errors.push(`字段 ${label} 的 control 目标字段名非法`);
        } else if (!fields.has(target)) {
          errors.push(
            `字段 ${label} 的 control 目标字段 ${target} 在同层不存在`,
          );
        } else if (target === label) {
          errors.push(`字段 ${label} 的 control 目标不能是源字段自身`);
        } else if (targets.has(target)) {
          errors.push(`字段 ${label} 的 control 目标字段 ${target} 重复`);
        } else {
          targets.add(target);
        }
      }
    }
    if (entry.condition === 'empty' || entry.condition === 'notEmpty') {
      if (entry.value !== undefined) {
        errors.push(`字段 ${label} 的空值联动不需要配置 value`);
      }
    } else if (entry.value === undefined) {
      errors.push(`字段 ${label} 的 control 比较条件必须配置 value`);
    } else if (
      ['in', 'notIn'].includes(entry.condition) &&
      !Array.isArray(entry.value)
    ) {
      errors.push(`字段 ${label} 的 in/notIn 联动 value 必须是数组`);
    } else if (
      !['in', 'notIn'].includes(entry.condition) &&
      entry.value !== null &&
      typeof entry.value === 'object'
    ) {
      errors.push(`字段 ${label} 的比较联动 value 必须是标量`);
    }
    if (entry.method !== undefined && !CONTROL_METHODS.includes(entry.method)) {
      errors.push(
        `字段 ${label} 的 control method 不支持：${String(entry.method)}`,
      );
    }
    if (
      entry.condition !== undefined &&
      !CONTROL_CONDITIONS.includes(entry.condition)
    ) {
      errors.push(
        `字段 ${label} 的 control condition 不支持：${String(entry.condition)}`,
      );
    }
  }
}

/**
 * 字段校验规则形状校验：条目键与 required/pattern/min/max 的类型、范围，
 * 与后端 ValidateValidation 同口径；未登记 mode（email/validator 等）直接拒绝。
 */
function validateValidate(validate: any, label: string, errors: string[]) {
  if (!Array.isArray(validate)) {
    errors.push(`字段 ${label} 的 validate 必须是数组`);
    return;
  }
  for (const entry of validate) {
    if (!entry || typeof entry !== 'object' || Array.isArray(entry)) {
      errors.push(`字段 ${label} 的校验规则条目必须是对象`);
      continue;
    }
    for (const key of Object.keys(entry)) {
      if (!VALIDATE_KEYS.includes(key)) {
        errors.push(`字段 ${label} 的校验规则条目包含未允许的键 ${key}`);
      }
    }
    if (
      !['required', 'pattern', 'min', 'max', 'mode'].some((key) => key in entry)
    ) {
      errors.push(`字段 ${label} 的校验规则条目不能为空`);
    }
    if (entry.mode !== undefined && !VALIDATE_MODES.includes(entry.mode)) {
      errors.push(`字段 ${label} 的校验方式不支持：${String(entry.mode)}`);
    }
    if (entry.required !== undefined && typeof entry.required !== 'boolean') {
      errors.push(`字段 ${label} 的 required 必须是布尔值`);
    }
    if (
      entry.message !== undefined &&
      (typeof entry.message !== 'string' || entry.message.length > 256)
    ) {
      errors.push(`字段 ${label} 的校验提示必须是 256 字以内的字符串`);
    }
    if (entry.type !== undefined && !VALIDATE_TYPES.includes(entry.type)) {
      errors.push(`字段 ${label} 的校验类型不支持：${String(entry.type)}`);
    }
    if (entry.trigger !== undefined && !isValidTrigger(entry.trigger)) {
      errors.push(
        `字段 ${label} 的校验触发方式不支持：${String(entry.trigger)}`,
      );
    }
    if (entry.adapter !== undefined && typeof entry.adapter !== 'boolean') {
      errors.push(`字段 ${label} 的校验器适配标记必须是布尔值`);
    }
    if (entry.pattern !== undefined) {
      if (typeof entry.pattern !== 'string') {
        errors.push(`字段 ${label} 的正则必须是字符串`);
      } else if (
        entry.pattern.length === 0 ||
        entry.pattern.length > MAX_PATTERN_LENGTH
      ) {
        errors.push(
          `字段 ${label} 的正则长度必须在 1~${MAX_PATTERN_LENGTH} 之间`,
        );
      } else {
        try {
          new RegExp(entry.pattern);
        } catch {
          errors.push(`字段 ${label} 的正则表达式非法`);
        }
      }
    }
    const min = readNumber(entry, 'min', label, errors);
    const max = readNumber(entry, 'max', label, errors);
    if (min !== undefined && max !== undefined && min > max) {
      errors.push(`字段 ${label} 的校验最小值不能大于最大值`);
    }
  }
}

function readNumber(
  entry: any,
  name: string,
  label: string,
  errors: string[],
): number | undefined {
  if (entry[name] === undefined) {
    return undefined;
  }
  if (typeof entry[name] !== 'number' || !Number.isFinite(entry[name])) {
    errors.push(`字段 ${label} 的校验 ${name} 必须是数字`);
    return undefined;
  }
  return entry[name];
}

function isValidTrigger(trigger: any): boolean {
  if (typeof trigger === 'string') {
    return VALIDATE_TRIGGERS.includes(trigger);
  }
  return (
    Array.isArray(trigger) &&
    trigger.length > 0 &&
    trigger.every(
      (item) => typeof item === 'string' && VALIDATE_TRIGGERS.includes(item),
    )
  );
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
