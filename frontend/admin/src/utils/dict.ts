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

// 匹配与标签回退逻辑收口在 @mud/stores，这里只转发，保持既有调用方不变
export { dictLabel, findDictOption } from '@mud/stores';
