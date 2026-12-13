// 由 scripts/gen-permissions.mjs 从 permission-dependencies.json 生成，禁止手改
import type { PermissionCode } from './permission-codes';

export const PERMISSION_DEPENDENCIES: Readonly<
  Partial<Record<PermissionCode, readonly PermissionCode[]>>
> = {
  'system:role:edit': ['system:role:query'],
  'system:user:add': [
    'system:post:query',
    'system:role:query',
    'system:user:query',
  ],
  'system:user:edit': [
    'system:post:query',
    'system:role:query',
    'system:user:query',
  ],
};
