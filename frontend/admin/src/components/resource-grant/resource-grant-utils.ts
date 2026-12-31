import type {
  ResourceAccessSchema,
  ResourceGrantActionOption,
} from '@/api/security/resource-grant';
import type { DeptTree } from '@/api/system/user/model';

export interface GrantEditorOption {
  label: string;
  value: number | string;
}

export function buildGrantActions(
  descriptor?: null | ResourceAccessSchema,
): ResourceGrantActionOption[] {
  return (descriptor?.actions ?? []).map((action) => ({
    bit: action.bit,
    code: action.code,
    label: action.name,
  }));
}

export function messageOf(error: unknown, fallback: string) {
  return error instanceof Error && error.message ? error.message : fallback;
}

export function flattenDepts(
  items: DeptTree[],
  parents: string[] = [],
): GrantEditorOption[] {
  const result: GrantEditorOption[] = [];
  for (const item of items) {
    const path = [...parents, item.label];
    result.push({ label: path.join(' / '), value: String(item.id) });
    if (item.children?.length) {
      result.push(...flattenDepts(item.children, path));
    }
  }
  return result;
}

/** 批量追加用户时过滤空值与已存在主体，同批重复也只保留一次 */
export function collectNewUserKeys(
  rows: { subjectId: string; subjectType: number }[],
  keys: string[],
  userSubjectType: number,
): string[] {
  const existing = new Set(
    rows
      .filter((row) => row.subjectType === userSubjectType)
      .map((row) => row.subjectId),
  );
  const added: string[] = [];
  for (const key of keys) {
    if (!key || existing.has(key)) {
      continue;
    }
    existing.add(key);
    added.push(key);
  }
  return added;
}

export function toggleActionBits(
  maskValue: string,
  bits: string[],
  checked: boolean,
): string {
  let mask = Number(maskValue);
  for (const bitValue of bits) {
    const bit = Number(bitValue);
    mask = checked ? mask | bit : mask & ~bit;
  }
  return String(mask);
}

export function findOptionLabel(
  options: GrantEditorOption[],
  value: string,
): string | undefined {
  return options.find((item) => String(item.value) === String(value))?.label;
}
