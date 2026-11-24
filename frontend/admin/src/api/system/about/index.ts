import type { AboutInfo } from './model';

import { alovaInstance } from '@/utils/http';

/**
 * 后端服务信息（版本/运行环境/运行时，登录即可访问）
 */
export function aboutInfo() {
  return alovaInstance.get<AboutInfo>('/system/about');
}
