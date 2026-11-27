import type { AiUsageOverview } from './model';

import { runtime } from '@/runtime';

enum Api {
  usageOverview = '/ai/usage/overview',
}

/** 用量总览（days 为统计窗口天数，后端夹在 [1, 90]；权限码 ai:usage:list，与模型配置分离） */
export function aiUsageOverview(days = 7) {
  return runtime.http.get<AiUsageOverview>(Api.usageOverview, {
    params: { days },
  });
}
