import type { ID } from '@/api/common';
import type { UserInfoResponse } from '@mud/contracts';

import { runtime } from '@/runtime';

export interface Role {
  dataScope: string;
  flag: boolean;
  roleId: ID;
  roleKey: string;
  roleName: string;
  roleSort: number;
  status: string;
  superAdmin: boolean;
}

export interface User {
  avatar: string;
  avatarUrl: string;
  createTime: string;
  deptId: ID;
  deptName: string;
  email: string;
  loginDate: string;
  loginIp: string;
  nickName: string;
  phoneNumber: string;
  remark: string;
  roles: Role[];
  sex: string;
  status: string;
  userId: ID;
  userName: string;
  userType: string;
}

/**
 * 获取用户信息
 * 存在返回null的情况(401) 不会抛出异常 需要手动抛异常
 */
export async function getUserInfoApi() {
  return runtime.http.get<null | UserInfoResponse>('/system/user/getInfo');
}
