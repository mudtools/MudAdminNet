import type { DictData } from '@mud/contracts';

import { runtime } from '@/runtime';
import { UnauthorizedException } from '@mud/contracts/http';

/** 字典数据（与后端 /system/dict/data/type/{dictType} 对应） */
export function getDictData(dictType: string) {
  return runtime.http.get<DictData[]>(
    `/system/dict/data/type/${encodeURIComponent(dictType)}`,
  );
}

/** 批量字典数据（与后端 /system/dict/data/types 对应，按类型分组；页面一次拉取多个字典） */
export function getDictDataBatch(dictTypes: string[]) {
  return runtime.http.get<Record<string, DictData[]>>(
    '/system/dict/data/types',
    { params: { dictTypes: dictTypes.join(',') } },
  );
}

/**
 * 字典全局版本号（在线端轻量校验用）。
 * 未登录返回 null，让轮询直接跳过本轮，不产生无意义的 401。
 */
export async function getDictVersion() {
  try {
    const version = await runtime.http.get<string>('/system/dict/data/version');
    const parsed = Number(version);
    return Number.isFinite(parsed) ? parsed : null;
  } catch (error) {
    if (error instanceof UnauthorizedException) {
      return null;
    }
    throw error;
  }
}
