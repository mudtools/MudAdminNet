/**
 * 编排节点参数渲染元数据：把后端组件描述符下发的 JSON Schema（paramSchema）
 * 收敛成前端可渲染的字段清单。
 *
 * 后端只下发 AiNodeParamSchema 的关键字子集（type/enum/minimum/maximum/
 * minLength/maxLength/minItems/items），这里只做「读」不做「校验」：
 * 合法性由编译端（POST /ai/orchestration/compile）唯一裁决，避免前后端两套规则漂移。
 */

export type WorkflowParamKind =
  'array' | 'boolean' | 'integer' | 'number' | 'object' | 'string';

/** 单个节点参数的渲染元数据 */
export interface WorkflowParamMeta {
  /** 参数名（对应 params 对象的键） */
  key: string;
  kind: WorkflowParamKind;
  required: boolean;
  /** enum 选项；空数组表示自由输入 */
  enumOptions: Array<{ label: string; value: number | string }>;
  /** array 元素类型，用于标签输入回写时的数值转换 */
  itemType?: 'integer' | 'number' | 'string' | null;
  maximum?: number;
  maxLength?: number;
  maxItems?: number;
  minimum?: number;
  /** 后端下发的字段说明（如有） */
  description?: string;
  /** 长文本走多行输入框（> 200 字符视为模板类字段） */
  multiline: boolean;
}

const ARRAY_ITEM_TYPES = ['integer', 'number', 'string'] as const;

function isPlainObject(value: unknown): value is Record<string, unknown> {
  return typeof value === 'object' && value !== null && !Array.isArray(value);
}

function readNumber(source: Record<string, unknown>, key: string) {
  const value = source[key];
  return typeof value === 'number' && Number.isFinite(value)
    ? value
    : undefined;
}

function normalizeKind(raw: Record<string, unknown>): WorkflowParamKind {
  const type = raw.type;
  if (typeof type !== 'string') {
    // 未声明类型时按「有 enum 视为字符串枚举」处理，其余回落字符串输入
    return 'string';
  }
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

function readEnumOptions(raw: Record<string, unknown>) {
  if (!Array.isArray(raw.enum)) {
    return [];
  }
  return raw.enum
    .filter((item) => item !== null && item !== undefined)
    .map((item) => ({
      label: String(item),
      value: typeof item === 'number' ? item : String(item),
    }));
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
    const itemTypeRaw =
      isPlainObject(item.items) && typeof item.items.type === 'string'
        ? item.items.type
        : null;
    return {
      key,
      kind,
      required: requiredKeys.has(key),
      enumOptions: readEnumOptions(item),
      itemType: ARRAY_ITEM_TYPES.includes(
        itemTypeRaw as (typeof ARRAY_ITEM_TYPES)[number],
      )
        ? (itemTypeRaw as 'integer' | 'number' | 'string')
        : null,
      maximum: readNumber(item, 'maximum'),
      maxLength,
      maxItems: readNumber(item, 'maxItems'),
      minimum: readNumber(item, 'minimum'),
      description:
        typeof item.description === 'string' ? item.description : undefined,
      multiline: kind === 'string' && (maxLength ?? 0) > 200,
    };
  });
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
