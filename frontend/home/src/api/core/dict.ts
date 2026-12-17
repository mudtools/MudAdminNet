import type { DictData } from '@mud/contracts';

import { runtime } from '@/runtime';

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
