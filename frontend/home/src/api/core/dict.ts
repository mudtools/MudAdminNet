import type { DictData } from '@mud/contracts';

import { runtime } from '@/runtime';

/** 字典数据（与后端 /system/dict/data/type/{dictType} 对应） */
export function getDictData(dictType: string) {
  return runtime.http.get<DictData[]>(
    `/system/dict/data/type/${encodeURIComponent(dictType)}`,
  );
}
