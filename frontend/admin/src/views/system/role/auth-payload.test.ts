import type { DeptOption } from '@/api/system/role/model';

import { describe, expect, it } from 'vitest';

import { resolveDeptScopeIds } from './auth-payload';

const deptTree = [
  {
    children: [
      { children: [], id: 11, label: '研发一组', parentId: 1, weight: 1 },
      { children: [], id: 12, label: '研发二组', parentId: 1, weight: 2 },
    ],
    id: 1,
    label: '研发部',
    parentId: 0,
    weight: 1,
  },
] as unknown as DeptOption[];

describe('resolveDeptScopeIds', () => {
  it('非自定义档位一律清空部门集合', () => {
    expect(resolveDeptScopeIds('1', true, [11], deptTree)).toEqual([]);
    expect(resolveDeptScopeIds('5', false, [11, 12], deptTree)).toEqual([]);
    expect(resolveDeptScopeIds(undefined, true, [11], deptTree)).toEqual([]);
  });

  it('自定义 + 关联模式补齐父级部门', () => {
    expect(resolveDeptScopeIds('2', true, [11], deptTree)).toEqual([1, 11]);
    expect(resolveDeptScopeIds('2', true, [11, 12], deptTree)).toEqual([
      1, 11, 12,
    ]);
  });

  it('自定义 + 独立模式按勾选原样提交', () => {
    expect(resolveDeptScopeIds('2', false, [11], deptTree)).toEqual([11]);
  });
});
