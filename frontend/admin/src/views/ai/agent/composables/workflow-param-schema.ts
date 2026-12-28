/**
 * 编排节点参数渲染元数据：把后端组件描述符下发的 JSON Schema（paramSchema）
 * 收敛成前端可渲染的字段清单。
 *
 * 合法性由编译端（POST /ai/orchestration/compile）唯一裁决；这里只解析展示与
 * 可见性元数据（type/enum/default/x-ui），不复刻业务校验规则。
 */

export type WorkflowParamKind =
  'array' | 'boolean' | 'integer' | 'number' | 'object' | 'string';

/** 与后端 AiNodeUiWidgets 闭集一一对应 */
export type WorkflowParamWidget =
  | 'assignments-editor'
  | 'code-textarea'
  | 'form-field-select'
  | 'input-map-editor'
  | 'json-schema-editor'
  | 'json-text'
  | 'knowledge-select'
  | 'mcp-select'
  | 'model-select'
  | 'radio-group'
  | 'retry-policy'
  | 'select'
  | 'sub-agent-select'
  | 'tool-select'
  | 'variable-textarea';

export type WorkflowParamGroup = 'basic' | 'io' | 'retry' | 'sampling';

export interface WorkflowParamVisibleWhen {
  param: string;
  in: unknown[];
}

/** 单个节点参数的渲染元数据 */
export interface WorkflowParamMeta {
  key: string;
  kind: WorkflowParamKind;
  required: boolean;
  title?: string;
  description?: string;
  widget?: WorkflowParamWidget;
  group?: WorkflowParamGroup;
  purpose?: string;
  rows?: number;
  defaultValue?: unknown;
  enumLabels?: Record<string, string>;
  /** enum 选项；空数组表示自由输入 */
  enumOptions: Array<{ label: string; value: number | string }>;
  /** array 的 items.enum 选项（含 items.x-ui.enumLabels 中文标签） */
  itemEnumOptions: Array<{ label: string; value: number | string }>;
  arrayItemKind?: 'enum' | 'object' | 'primitive';
  /** array 元素类型，用于标签输入回写时的数值转换；longId 强制 string */
  itemType?: 'integer' | 'number' | 'string' | null;
  maximum?: number;
  maxLength?: number;
  maxItems?: number;
  minimum?: number;
  visibleWhen?: WorkflowParamVisibleWhen;
  multiline: boolean;
  /** 原始字段 Schema 引用，供 retryPolicy / assignments 等结构化子表单读取嵌套定义 */
  raw: Record<string, unknown>;
}

const ARRAY_ITEM_TYPES = ['integer', 'number', 'string'] as const;

const WIDGET_SET = new Set<string>([
  'assignments-editor',
  'code-textarea',
  'form-field-select',
  'input-map-editor',
  'json-schema-editor',
  'json-text',
  'knowledge-select',
  'mcp-select',
  'model-select',
  'radio-group',
  'retry-policy',
  'select',
  'sub-agent-select',
  'tool-select',
  'variable-textarea',
]);

const GROUP_SET = new Set<string>(['basic', 'io', 'retry', 'sampling']);

function isPlainObject(value: unknown): value is Record<string, unknown> {
  return typeof value === 'object' && value !== null && !Array.isArray(value);
}

function readNumber(source: Record<string, unknown>, key: string) {
  const value = source[key];
  return typeof value === 'number' && Number.isFinite(value)
    ? value
    : undefined;
}

function readString(source: Record<string, unknown>, key: string) {
  const value = source[key];
  return typeof value === 'string' && value.length > 0 ? value : undefined;
}

function readEnumLabels(raw: Record<string, unknown>): Record<string, string> {
  const ui = isPlainObject(raw['x-ui']) ? raw['x-ui'] : {};
  const labels = isPlainObject(ui.enumLabels) ? ui.enumLabels : {};
  const result: Record<string, string> = {};
  for (const [key, value] of Object.entries(labels)) {
    if (typeof value === 'string') {
      result[key] = value;
    }
  }
  return result;
}

/** 读取任意字段 Schema 的 enum + x-ui.enumLabels 选项 */
export function readSchemaEnumOptions(
  raw: unknown,
): Array<{ label: string; value: number | string }> {
  if (!isPlainObject(raw) || !Array.isArray(raw.enum)) {
    return [];
  }
  const labels = readEnumLabels(raw);
  return raw.enum
    .filter((item) => item !== null && item !== undefined)
    .map((item) => ({
      label: labels[String(item)] ?? String(item),
      value: typeof item === 'number' ? item : String(item),
    }));
}

function normalizeKind(raw: Record<string, unknown>): WorkflowParamKind {
  const type = raw.type;
  if (
    type === 'array' ||
    type === 'boolean' ||
    type === 'integer' ||
    type === 'number' ||
    type === 'object' ||
    type === 'string'
  ) {
    return type;
  }
  return 'string';
}

function readVisibleWhen(raw: Record<string, unknown>) {
  const ui = isPlainObject(raw['x-ui']) ? raw['x-ui'] : {};
  const vw = isPlainObject(ui.visibleWhen) ? ui.visibleWhen : undefined;
  if (
    !vw ||
    typeof vw.param !== 'string' ||
    !vw.param ||
    !Array.isArray(vw.in)
  ) {
    return undefined;
  }
  return { param: vw.param, in: vw.in };
}

function readWidget(raw: Record<string, unknown>) {
  const ui = isPlainObject(raw['x-ui']) ? raw['x-ui'] : {};
  const widget = ui.widget;
  return typeof widget === 'string' && WIDGET_SET.has(widget)
    ? (widget as WorkflowParamWidget)
    : undefined;
}

function readGroup(raw: Record<string, unknown>) {
  const ui = isPlainObject(raw['x-ui']) ? raw['x-ui'] : {};
  const group = ui.group;
  return typeof group === 'string' && GROUP_SET.has(group)
    ? (group as WorkflowParamGroup)
    : undefined;
}

/**
 * 读取节点参数元数据：保持后端 properties 声明顺序，缺失/畸形属性一律安全降级，
 * 保证面板在异常 Schema 下仍可编辑已声明字段。
 */
export function readWorkflowParamMetas(
  schema?: null | Record<string, unknown>,
): WorkflowParamMeta[] {
  if (!isPlainObject(schema)) {
    return [];
  }
  const properties = isPlainObject(schema.properties) ? schema.properties : {};
  const requiredList = Array.isArray(schema.required) ? schema.required : [];
  const requiredKeys = new Set(
    requiredList.filter((item): item is string => typeof item === 'string'),
  );

  return Object.entries(properties).map(([key, raw]) => {
    const item = isPlainObject(raw) ? raw : {};
    const kind = normalizeKind(item);
    const maxLength = readNumber(item, 'maxLength');
    const ui = isPlainObject(item['x-ui']) ? item['x-ui'] : {};
    const items = isPlainObject(item.items) ? item.items : undefined;
    const itemTypeRaw =
      items && typeof items.type === 'string' ? items.type : null;
    const itemEnumOptions = readSchemaEnumOptions(items);
    const longId = item.format === 'longId' || items?.format === 'longId';
    const itemType =
      longId || itemTypeRaw === 'string'
        ? 'string'
        : itemTypeRaw &&
            ARRAY_ITEM_TYPES.includes(
              itemTypeRaw as (typeof ARRAY_ITEM_TYPES)[number],
            )
          ? (itemTypeRaw as 'integer' | 'number')
          : null;

    const enumLabels = readEnumLabels(item);
    const meta: WorkflowParamMeta = {
      key,
      kind,
      required: requiredKeys.has(key),
      enumOptions: readSchemaEnumOptions(item),
      itemEnumOptions,
      multiline: kind === 'string' && (maxLength ?? 0) > 200,
      raw: item,
    };
    if (kind === 'array') {
      meta.arrayItemKind = itemEnumOptions.length
        ? 'enum'
        : items?.type === 'object'
          ? 'object'
          : 'primitive';
      meta.itemType = itemType;
    }
    const title = readString(item, 'title');
    const description = readString(item, 'description');
    const widget = readWidget(item);
    const group = readGroup(item);
    const purpose = readString(ui, 'purpose');
    const rows = readNumber(ui, 'rows');
    const maximum = readNumber(item, 'maximum');
    const minimum = readNumber(item, 'minimum');
    const maxItems = readNumber(item, 'maxItems');
    const visibleWhen = readVisibleWhen(item);
    if (title) meta.title = title;
    if (description) meta.description = description;
    if (widget) meta.widget = widget;
    if (group) meta.group = group;
    if (purpose) meta.purpose = purpose;
    if (rows !== undefined) meta.rows = rows;
    if (maximum !== undefined) meta.maximum = maximum;
    if (minimum !== undefined) meta.minimum = minimum;
    if (maxItems !== undefined) meta.maxItems = maxItems;
    if (maxLength !== undefined) meta.maxLength = maxLength;
    if ('default' in item) meta.defaultValue = item.default;
    if (Object.keys(enumLabels).length > 0) meta.enumLabels = enumLabels;
    if (visibleWhen) meta.visibleWhen = visibleWhen;
    return meta;
  });
}

/** 汇总字段默认值表，供 visibleWhen 在参数未显式配置时按 Schema default 比较 */
export function workflowParamDefaults(metas: WorkflowParamMeta[]) {
  const defaults: Record<string, unknown> = {};
  for (const meta of metas) {
    if (meta.defaultValue !== undefined) {
      defaults[meta.key] = meta.defaultValue;
    }
  }
  return defaults;
}

/** visibleWhen 判定：当前值缺失时用默认值表补齐，避免把缺省值误判为隐藏 */
export function isParamVisible(
  meta: WorkflowParamMeta,
  currentParams: Record<string, unknown>,
  defaults?: Record<string, unknown>,
) {
  const when = meta.visibleWhen;
  if (!when) {
    return true;
  }
  const value = currentParams[when.param] ?? defaults?.[when.param];
  return when.in.some((candidate) => candidate === value);
}

/** 工具候选提示与范围提示（沿用后端 title/description 与既有 i18n 键） */
export function buildWorkflowParamHint(
  meta: WorkflowParamMeta,
  t: (key: string, args?: Record<string, unknown>) => string,
) {
  const parts: string[] = [];
  if (meta.description) {
    parts.push(meta.description);
  }
  if (meta.enumOptions.length > 0) {
    parts.push(
      t('pages.ai.agent.paramEnum', {
        values: meta.enumOptions.map((item) => item.label).join(' / '),
      }),
    );
  }
  if (meta.minimum !== undefined || meta.maximum !== undefined) {
    parts.push(
      t('pages.ai.agent.paramRange', {
        max: meta.maximum ?? '-',
        min: meta.minimum ?? '-',
      }),
    );
  }
  if (meta.maxLength !== undefined) {
    parts.push(t('pages.ai.agent.paramMaxLength', { count: meta.maxLength }));
  }
  if (meta.maxItems !== undefined) {
    parts.push(t('pages.ai.agent.paramMaxItems', { count: meta.maxItems }));
  }
  return parts.length > 0 ? parts.join('；') : undefined;
}

/** 标签输入回写：整数/浮点数组需要数值化，非法片段直接丢弃而不是写入 NaN */
export function toWorkflowArrayValue(
  values: string[],
  itemType?: 'integer' | 'number' | 'string' | null,
) {
  return values
    .map((value) => value.trim())
    .filter(Boolean)
    .map((value) => {
      if (itemType === 'integer') {
        const parsed = Number.parseInt(value, 10);
        return Number.isNaN(parsed) ? null : parsed;
      }
      if (itemType === 'number') {
        const parsed = Number.parseFloat(value);
        return Number.isNaN(parsed) ? null : parsed;
      }
      return value;
    })
    .filter((value): value is number | string => value !== null);
}

/** 数值数组 → 标签输入的可编辑字符串；空值与 null 直接剔除 */
export function fromWorkflowArrayValue(value: unknown): string[] {
  if (!Array.isArray(value)) {
    return [];
  }
  return value
    .filter((item) => item !== null && item !== undefined)
    .map((item) => String(item))
    .filter((item) => item.length > 0);
}
