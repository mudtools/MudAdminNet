import type { DictOption } from '@mud/stores';

import { dictDataInfo, dictDataInfoBatch } from '@/api/system/dict/dict-data';
import { useDictStore } from '@/stores/dict';

/**
 * 一般是Select, Radio, Checkbox等组件使用
 * @warning 注意内部为异步实现 所以不要写这种`getDictOptions()[0]`的代码 会获取不到
 * @warning 需要保持`formatNumber`统一 在所有调用地方需要一致 不能出现A处为string B处为number
 *
 * @param dictName 字典名称
 * @param formatNumber 是否格式化字典value为number类型
 * @returns Options数组
 */
export function getDictOptions(dictName: string, formatNumber = false) {
  // 传入批量加载器：同一事件循环内的多个字典合并为一次请求，减少页面并发次数
  return useDictStore().fetchDictOptions(
    dictName,
    dictDataInfo,
    formatNumber,
    dictDataInfoBatch,
  );
}

/**
 * 当前字典类型是否正在取数（供 DictTag 区分加载态与空字典）。
 * @param dictName 字典名称
 */
export function isDictLoading(dictName: string) {
  return useDictStore().isDictLoading(dictName);
}

/**
 * 按值匹配字典项：数字与字符串统一按字符串比较，避免 `'0' !== 0` 造成漏匹配。
 * @param options 字典选项（getDictOptions 的结果）
 * @param value 待匹配值
 */
export function findDictOption(
  options: DictOption[],
  value?: null | number | string,
): DictOption | undefined {
  if (value === undefined || value === null) {
    return undefined;
  }
  const text = String(value);
  return options.find(
    (item) => String(item.value) === text || item.dictValue === text,
  );
}

/**
 * 取字典标签；未命中回退原始值，避免脏数据渲染成空白。
 * @param options 字典选项（getDictOptions 的结果）
 * @param value 待匹配值
 */
export function dictLabel(
  options: DictOption[],
  value?: null | number | string,
): string {
  if (value === undefined || value === null) {
    return '';
  }
  return findDictOption(options, value)?.label ?? String(value);
}
