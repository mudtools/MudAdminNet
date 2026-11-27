import type { DeptOption } from '@/api/system/role/model';

import { findGroupParentIds } from '@/utils';
import { uniq } from 'lodash-es';

/**
 * 计算数据权限提交的部门集合（与后端 `data-scope` 接口语义对齐）：
 * - 非"自定义(2)"档位一律清空，服务端也会再兜底清空；
 * - 自定义 + 树关联模式（deptCheckStrictly=true）补齐已选部门的父级，避免只存叶子导致树回显缺父节点；
 * - 自定义 + 独立模式（deptCheckStrictly=false）按用户勾选原样提交。
 */
export function resolveDeptScopeIds(
  dataScope: string | undefined,
  deptCheckStrictly: boolean,
  deptIds: (number | string)[],
  deptTree: DeptOption[],
): (number | string)[] {
  if (dataScope !== '2') {
    return [];
  }
  if (!deptCheckStrictly) {
    return deptIds;
  }
  const parentIds = findGroupParentIds(deptTree, deptIds as number[], {
    id: 'id',
  });
  return uniq([...parentIds, ...deptIds]);
}
