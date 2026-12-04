import { runtime } from '@/runtime';

export interface SocialBinding {
  id: string;
  source?: string;
  userName?: string;
  nickName?: string;
  email?: string;
  avatar?: string;
  createTime?: string;
}

export function listSocialBindings() {
  return runtime.http.get<SocialBinding[]>('/system/social/list');
}

export function unbindSocial(id: string) {
  // 解绑是写操作，走 deleteWithMsg 以便统一成功/失败提示
  return runtime.http.deleteWithMsg<void>(`/auth/unlock/${id}`);
}
