import type {
  FieldPermissionMode,
  FieldPermissionRow,
} from './types';

/**
 * 字段级表单权限（node.ext.FormFieldPermissionEnum）。
 * 契约：JSON 对象 { "字段路径": "hidden|readonly|required|editable" }；
 * 键与 /workflow/form/{id}/fields 的 path 一致，非法值按可编辑处理。
 */
export const FIELD_PERMISSION_EXT_CODE = 'FormFieldPermissionEnum';

export function parseFieldPermissions(raw: unknown): FieldPermissionRow[] {
  if (typeof raw !== 'string' || !raw.trim()) return [];
  try {
    const map = JSON.parse(raw) as Record<string, unknown>;
    if (!map || typeof map !== 'object' || Array.isArray(map)) return [];
    return Object.entries(map).map(([field, value]) => ({
      field,
      mode: normalizeMode(value),
    }));
  } catch {
    return [];
  }
}

export function buildFieldPermissionMap(
  rows: FieldPermissionRow[],
): Record<string, FieldPermissionMode> {
  const map: Record<string, FieldPermissionMode> = {};
  for (const row of rows) {
    const key = row.field.trim();
    if (key) map[key] = row.mode;
  }
  return map;
}

function normalizeMode(value: unknown): FieldPermissionMode {
  const text = String(value ?? '')
    .trim()
    .toLowerCase();
  if (text === 'hidden') return 'hidden';
  if (text === 'readonly') return 'readonly';
  if (text === 'required') return 'required';
  return 'editable';
}
