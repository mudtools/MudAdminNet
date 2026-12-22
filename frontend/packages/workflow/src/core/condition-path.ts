/** 条件路径：顶层系统变量或 formData 下的对象成员/数组下标。 */

export type ConditionPathSegment =
  { index: number; kind: 'index' } | { key: string; kind: 'key' };

export interface ConditionPath {
  root: 'formData' | 'variable';
  segments: ConditionPathSegment[];
  variable: string;
}

const ROOT_PATTERN = /^(formData|[A-Za-z_][A-Za-z0-9_]*)/;
const FORBIDDEN_KEYS = new Set(['__proto__', 'constructor', 'prototype']);

/** 解析路径；拒绝原型键、负数下标、属性注入和空路径。 */
export function parseConditionPath(raw: unknown): ConditionPath | null {
  if (typeof raw !== 'string' || !raw || raw.length > 256 || raw.trim() !== raw)
    return null;
  const rootMatch = ROOT_PATTERN.exec(raw);
  if (!rootMatch) return null;
  const variable = rootMatch[1];
  if (!variable) return null;
  if (FORBIDDEN_KEYS.has(variable)) return null;
  const segments: ConditionPathSegment[] = [];
  let cursor = variable.length;
  while (cursor < raw.length) {
    const current = raw[cursor];
    if (current === '.') {
      const match = /^[A-Za-z_][A-Za-z0-9_]*/.exec(raw.slice(cursor + 1));
      if (!match) return null;
      const key = match[0];
      if (FORBIDDEN_KEYS.has(key)) return null;
      segments.push({ key, kind: 'key' });
      cursor += key.length + 1;
      continue;
    }
    if (current === '[') {
      const match = /^\[(\d+)\]/.exec(raw.slice(cursor));
      if (!match) return null;
      const index = Number(match[1]);
      if (!Number.isSafeInteger(index) || index > 2_147_483_647) return null;
      segments.push({ index, kind: 'index' });
      cursor += match[0].length;
      continue;
    }
    return null;
  }
  if (
    segments.length > 32 ||
    (variable === 'formData' && segments.length === 0)
  ) {
    return null;
  }
  return {
    root: variable === 'formData' ? 'formData' : 'variable',
    segments,
    variable,
  };
}

export function validateConditionPath(raw: unknown): null | string {
  return parseConditionPath(raw)
    ? null
    : '条件路径非法，仅支持变量、formData.* 与数组下标';
}

/** 提取条件中的表单字段路径；系统变量或非法路径返回 null。 */
export function conditionFormFieldPath(raw: unknown): null | string {
  const path = parseConditionPath(raw);
  if (!path || path.root !== 'formData') return null;
  return path.segments.reduce<string>(
    (result, segment) =>
      segment.kind === 'index'
        ? `${result}[${segment.index}]`
        : result
          ? `${result}.${segment.key}`
          : segment.key,
    '',
  );
}

/** 将表单内路径转换为条件引用。 */
export function formDataPath(path: string): string {
  return `formData.${path}`;
}

/** 路径存在性判断；不把缺失值当作 false 或 0。 */
export function hasConditionPath(data: unknown, raw: string): boolean {
  const path = parseConditionPath(raw);
  if (!path || data === null || typeof data !== 'object') return false;
  if (!Object.hasOwn(data, path.variable)) return false;
  const rootValue = (data as Record<string, unknown>)[path.variable];
  return readSegments(rootValue, path.segments, 0).exists;
}

/** 按条件路径读取值。 */
export function getConditionPathValue(data: unknown, raw: string): unknown {
  const path = parseConditionPath(raw);
  if (!path || data === null || typeof data !== 'object') return undefined;
  if (!Object.hasOwn(data, path.variable)) return undefined;
  const rootValue = (data as Record<string, unknown>)[path.variable];
  const result = readSegments(rootValue, path.segments, 0);
  return result.exists ? result.value : undefined;
}

function readSegments(
  value: unknown,
  segments: ConditionPathSegment[],
  index: number,
): { exists: boolean; value?: unknown } {
  if (index >= segments.length) return { exists: true, value };
  const segment = segments[index];
  if (!segment) return { exists: false };
  if (value === null || typeof value !== 'object') return { exists: false };
  if (segment.kind === 'index') {
    if (
      !Array.isArray(value) ||
      segment.index >= value.length ||
      !(segment.index in value)
    ) {
      return { exists: false };
    }
    return readSegments(value[segment.index], segments, index + 1);
  }
  if (Array.isArray(value) || !Object.hasOwn(value, segment.key))
    return { exists: false };
  return readSegments(
    (value as Record<string, unknown>)[segment.key],
    segments,
    index + 1,
  );
}
