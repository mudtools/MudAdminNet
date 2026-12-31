import type { DeptTree } from '@/api/system/user/model';

export interface GrantEditorOption {
  label: string;
  value: number | string;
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
