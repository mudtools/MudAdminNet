import type { SocialInfo } from './model';

import { runtime } from '@/runtime';

enum Api {
  socialList = '/system/social/list',
}

/**
 * 获取绑定的社交信息列表
 * @returns info
 */
export function socialList() {
  return runtime.http.get<SocialInfo[]>(Api.socialList);
}
