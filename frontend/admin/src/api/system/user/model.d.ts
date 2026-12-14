import type { ID, IDS } from '@/api/common';

/**
 * @description: 用户导入
 * @param updateSupport 是否覆盖数据
 * @param file excel文件
 */
export interface UserImportParam {
  updateSupport: boolean;
  file: Blob | File;
}

/**
 * @description: 重置密码
 */
export interface ResetPwdParam {
  userId: string;
  password: string;
}

export interface Dept {
  deptId: ID;
  parentId: ID;
  parentName?: string;
  ancestors: string;
  deptName: string;
  orderNum: number;
  leader: string;
  phone?: string;
  email?: string;
  status: string;
  createTime?: string;
}

export interface Role {
  roleId: string;
  roleName: string;
  roleKey: string;
  roleSort: number;
  dataScope: string;
  menuCheckStrictly?: boolean;
  deptCheckStrictly?: boolean;
  status: string;
  remark: string;
  createTime?: string;
  flag: boolean;
  superAdmin: boolean;
}

export interface User {
  userId: string;
  /** 主部门id（数据权限基准） */
  deptId: ID;
  /** 完整部门集合（主部门置首，含兼职） */
  deptIds?: IDS | null;
  /** 工号（三方通讯录工号） */
  employeeNo?: null | string;
  managerId?: null | string;
  userName: string;
  nickName: string;
  userType: string;
  email: string;
  phoneNumber: string;
  sex: string;
  avatar?: string;
  avatarUrl?: string;
  status: string;
  loginIp: string;
  loginDate: string;
  remark: string;
  createTime: string;
  dept: Dept;
  roles: Role[];
  roleIds?: string[];
  postIds?: IDS;
  roleId: string;
  /** 主部门名 */
  deptName: string;
  /** 完整部门名（主部门 + 兼职，逗号分隔） */
  deptNames?: null | string;
  /** 兼职部门名（不含主部门） */
  partTimeDeptNames?: null | string[];
  /** 乐观锁版本号（编辑提交回传做强 CAS） */
  version?: number;
}

export interface Post {
  postId: ID;
  postCode: string;
  postName: string;
  postSort: number;
  status: string;
  remark: string;
  createTime: string;
}

/**
 * @description 用户信息
 * @param user 用户个人信息
 * @param roleIds 角色IDS 不传id为空
 * @param roles 所有的角色
 * @param postIds 岗位IDS 不传id为空
 * @param posts 所有的岗位
 */
export interface UserInfoResponse {
  user?: User;
  roleIds?: string[];
  roles: Role[];
  postIds?: IDS;
  posts?: Post[];
}

/**
 * @description: 部门树
 */
export interface DeptTree {
  id: ID;
  /**
   * antd组件必须要这个属性 实际是没有这个属性的
   */
  key: string;
  parentId: ID;
  label: string;
  weight: number;
  children?: DeptTree[];
}

export interface DeptTreeData {
  id: ID;
  label: string;
  children?: DeptTreeData[];
}
