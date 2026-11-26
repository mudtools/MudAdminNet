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
  return runtime.http.delete<void>(`/auth/unlock/${id}`);
}
