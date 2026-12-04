import type { UserInfoResponse } from '@mud/contracts';

import { runtime } from '@/runtime';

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

export function getUserInfo() {
  return runtime.http.get<UserInfoResponse>('/system/user/getInfo');
}

export function getUserProfile() {
  return runtime.http.get<UserProfile>('/system/user/profile');
}
