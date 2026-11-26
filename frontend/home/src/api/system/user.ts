import { runtime } from '@/runtime';

export interface BizUser {
  avatar?: number | string;
  avatarUrl?: string;
  createTime?: string;
  deptId?: string;
  deptName?: string;
  email?: string;
  gender?: string;
  loginDate?: string;
  managerName?: string;
  nickName: string;
  phoneNumber?: string;
  realName?: string;
  roles?: { roleName: string }[];
  userId: string;
  userName: string;
}

export interface ProfileUser {
  avatarUrl?: string;
  deptName?: string;
  email?: string;
  gender?: string;
  loginDate?: string;
  nickName?: string;
  phoneNumber?: string;
  userId: string;
  userName?: string;
}

export interface UserProfile {
  postGroup?: string;
  roleGroup?: string;
  user?: ProfileUser;
}

export interface UserInfoResponse {
  permissions?: string[];
  roles?: string[];
  user?: BizUser;
}

export function getUserInfo() {
  return runtime.http.get<UserInfoResponse>('/system/user/getInfo');
}

export function getUserProfile() {
  return runtime.http.get<UserProfile>('/system/user/profile');
}
