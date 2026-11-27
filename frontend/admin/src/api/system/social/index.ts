import type { SocialInfo } from './model';

import { alovaInstance } from '@/utils/http';

enum Api {
  socialList = '/system/social/list',
}

/**
 * 获取绑定的社交信息列表
 * @returns info
 */
export function socialList() {
  return alovaInstance.get<SocialInfo[]>(Api.socialList);
}
