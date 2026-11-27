import type { AboutInfo } from './model';

import { runtime } from '@/runtime';

/**
 * 后端服务信息（版本/运行环境/运行时，登录即可访问）
 */
export function aboutInfo() {
  return runtime.http.get<AboutInfo>('/system/about');
}
