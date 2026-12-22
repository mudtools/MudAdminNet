import type { ID } from '@/api/common';

export interface Role {
  roleId: ID;
  roleName: string;
  roleKey: string;
  roleSort: number;
  dataScope: string;
  menuCheckStrictly: boolean;
  deptCheckStrictly: boolean;
  status: string;
  remark: string;
  createTime: string;
  // 用户是否存在此角色标识 默认不存在
  flag: boolean;
  superAdmin: boolean;
  /** 已授权菜单所属域（admin/biz），空数组表示尚未授权任何菜单 */
  authorizedDomains?: string[];
  /** 乐观锁版本号（编辑/权限分配提交回传做强 CAS） */
  version?: number;
}

export interface DeptOption {
  id: ID;
  parentId: ID;
  label: string;
  weight: number;
  children: DeptOption[];
  key: string; // 实际上不存在 ide报错
}

export interface DeptResp {
  checkedKeys: number[];
  depts: DeptOption[];
}
