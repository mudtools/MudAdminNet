import type {
  AiMetadataFilter,
  AiMetadataFilterCondition,
} from '@/api/ai/knowledge/model';

/**
 * 元数据过滤条件构造（PRD-20 F5.3）：把手写 JSON 升级为「字段下拉（来自库级 schema）
 * → 操作符下拉 → 值输入」的结构化条件组，并在提交前本地校验，避免静默忽略非法条件。
 * 纯函数、无组件依赖，配套单测见 __tests__/metadata-filter.test.ts。
 */

/** 库级元数据字段声明（与后端 AiKnowledgeMetadataSchema 的存储形态一致）。 */
export interface MetadataField {
  key: string;
  type?: null | string;
  description?: null | string;
  enum?: null | string[];
  important?: boolean;
}

/** 单个条件的编辑草稿；value 统一按字符串录入，提交时再按操作符语义解释。 */
export interface MetadataFilterDraftCondition {
  key: string;
  op: string;
  value: string;
}

export interface MetadataFilterDraft {
  logic: 'and' | 'or';
  conditions: MetadataFilterDraftCondition[];
}

/**
 * 操作符目录：与后端 AiMetadataOperators 的 14 个归一化值一一对应。
 * 不含展示文案——纯函数层只输出 i18n key（见 verify-panel 的 OPERATOR_LABEL_KEYS），
 * 避免用户可见中文硬编码。
 */
export const metadataFilterOperators = [
  { value: 'contains', valueRequired: true },
  { value: 'not contains', valueRequired: true },
  { value: 'in', valueRequired: true },
  { value: 'not in', valueRequired: true },
  { value: 'start with', valueRequired: true },
  { value: 'end with', valueRequired: true },
  { value: 'empty', valueRequired: false },
  { value: 'not empty', valueRequired: false },
  { value: '=', valueRequired: true },
  { value: '≠', valueRequired: true },
  { value: '>', valueRequired: true },
  { value: '<', valueRequired: true },
  { value: '≥', valueRequired: true },
  { value: '≤', valueRequired: true },
] as const;

const operatorValues = new Set<string>(
  metadataFilterOperators.map((item) => item.value),
);

/**
 * 解析库级 schema JSON；兼容对象包裹（{"fields":[...]}）与裸数组两种存储形态，
 * 非法内容返回空数组（表示未声明字段，不启用构造器）。
 */
export function parseMetadataSchema(json?: null | string): MetadataField[] {
  if (!json || !json.trim()) {
    return [];
  }
  try {
    const parsed: unknown = JSON.parse(json);
    const list = Array.isArray(parsed)
      ? parsed
      : (parsed as { fields?: unknown }).fields;
    if (!Array.isArray(list)) {
      return [];
    }
    return list.flatMap((item) => {
      if (typeof item !== 'object' || item === null) {
        return [];
      }
      const record = item as Record<string, unknown>;
      const key = typeof record.key === 'string' ? record.key.trim() : '';
      if (!key) {
        return [];
      }
      const enumValues = Array.isArray(record.enum)
        ? record.enum.filter(
            (value): value is string =>
              typeof value === 'string' && !!value.trim(),
          )
        : null;
      return [
        {
          key,
          type: typeof record.type === 'string' ? record.type : null,
          description:
            typeof record.description === 'string' ? record.description : null,
          enum: enumValues && enumValues.length > 0 ? enumValues : null,
          important: record.important === true,
        },
      ];
    });
  } catch {
    return [];
  }
}

export function createEmptyFilterDraft(): MetadataFilterDraft {
  return { logic: 'and', conditions: [] };
}

/** 单条校验错误的结构化描述；组件按 code 选择 i18n 文案（key 静态可分析）。 */
export type MetadataFilterError =
  | {
      allowed: string;
      code: 'enumMismatch';
      index: number;
      key: string;
      received: string;
    }
  | { code: 'emptyItem'; index: number }
  | { code: 'missingField'; index: number }
  | { code: 'unknownField'; index: number; key: string }
  | { code: 'unsupportedOp'; index: number; op: string }
  | { code: 'valueRequired'; index: number; op: string };

/**
 * 草稿 → 提交载荷。空草稿返回 null（不过滤）；
 * 存在错误时 filter 为 null 且 errors 逐条给出结构化原因（组件翻译后展示，提交被拦截）。
 */
export function buildMetadataFilter(
  draft: MetadataFilterDraft,
  fields: readonly MetadataField[],
): { errors: MetadataFilterError[]; filter: AiMetadataFilter | null } {
  const conditions = draft.conditions.filter(
    (condition) =>
      condition.key.trim() || condition.op || condition.value.trim(),
  );
  if (conditions.length === 0) {
    return { errors: [], filter: null };
  }

  const fieldMap = new Map(fields.map((field) => [field.key, field]));
  const errors: MetadataFilterError[] = [];
  const built: AiMetadataFilterCondition[] = [];

  conditions.forEach((condition, index) => {
    const key = condition.key.trim();
    const field = fieldMap.get(key);
    if (!key) {
      errors.push({ code: 'missingField', index });
      return;
    }
    if (fields.length > 0 && !field) {
      errors.push({ code: 'unknownField', index, key });
      return;
    }
    if (!operatorValues.has(condition.op)) {
      errors.push({ code: 'unsupportedOp', index, op: condition.op });
      return;
    }

    const op = condition.op;
    const valueRequired = metadataFilterOperators.find(
      (item) => item.value === op,
    )?.valueRequired;
    const rawValue = condition.value.trim();
    if (valueRequired && !rawValue) {
      errors.push({ code: 'valueRequired', index, op });
      return;
    }

    if (field?.enum && rawValue) {
      const enumValues = field.enum;
      const candidates =
        op === 'in' || op === 'not in'
          ? rawValue.split(',').map((item) => item.trim())
          : [rawValue];
      const invalid = candidates.filter((item) => !enumValues.includes(item));
      if (candidates.some((item) => !item)) {
        errors.push({ code: 'emptyItem', index });
        return;
      }
      if (invalid.length > 0) {
        errors.push({
          allowed: enumValues.join(','),
          code: 'enumMismatch',
          index,
          key,
          received: invalid.join(','),
        });
        return;
      }
    }

    built.push(
      valueRequired ? { key, op, value: rawValue } : { key, op, value: null },
    );
  });

  if (errors.length > 0 || built.length === 0) {
    return { errors, filter: null };
  }
  return {
    errors: [],
    filter: {
      conditions: built,
      logic: draft.logic === 'or' ? 'or' : 'and',
    },
  };
}
