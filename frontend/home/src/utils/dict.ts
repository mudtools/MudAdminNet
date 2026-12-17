import type { DictOption } from '@mud/stores';

import { getDictData } from '@/api/core/dict';
import { useDictStore } from '@mud/stores';

/**
 * 字典选项取数器（与管理端同口径）：先读 store 缓存，未命中经共享取数状态机拉取并写回。
 * 共享业务组件（SearchForm 的字典字段）通过 bootstrap 注入的 resolver 调用。
 */
export function getDictOptions(dictType: string): DictOption[] {
  return useDictStore().fetchDictOptions(dictType, getDictData);
}

/**
 * 当前字典类型是否正在取数（供 DictTag 区分加载态与空字典）。
 * @param dictType 字典类型
 */
export function isDictLoading(dictType: string) {
  return useDictStore().isDictLoading(dictType);
}
