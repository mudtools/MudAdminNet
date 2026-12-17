import type { DictData } from '@mud/contracts';
import type { ApplicationRuntime } from '@mud/core';
import type { DictOption } from '@mud/stores';

import { computed } from 'vue';

import { useRuntime } from '@/utils/inject';
import { UnauthorizedException } from '@mud/contracts/http';
import { useDictStore } from '@mud/stores';

/**
 * 移动端字典选项：复用共享取数状态机（单飞、失败退避），返回响应式只读列表。
 * 必须在 setup 内调用——取数器依赖组合根注入的 runtime。
 */
export function useDictOptions(dictType: string) {
  const store = useDictStore();
  const runtime = useRuntime();
  const fetcher = (type: string) =>
    runtime.http.get<DictData[]>(
      `/system/dict/data/type/${encodeURIComponent(type)}`,
      { errorMessageMode: 'none' },
    );
  // 批量加载器：同一事件循环内多个字典页签/筛选项合并为一次请求
  const batchFetcher = (types: string[]) =>
    runtime.http.get<Record<string, DictData[]>>('/system/dict/data/types', {
      errorMessageMode: 'none',
      params: { dictTypes: types.join(',') },
    });
  store.fetchDictOptions(dictType, fetcher, false, batchFetcher);
  return computed(() => store.getDictOptions(dictType));
}

/**
 * 字典全局版本号（在线端轻量校验用）。
 * 未登录返回 null，让轮询直接跳过本轮，不产生无意义的 401。
 */
export async function fetchDictVersion(
  runtime: Pick<ApplicationRuntime, 'http'>,
) {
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

/** 按值匹配字典项；未命中返回 undefined，由调用方决定兜底文案。 */
export function findDictOption(
  options: DictOption[],
  value?: null | number | string,
): DictOption | undefined {
  if (value === undefined || value === null) return undefined;
  const text = String(value);
  return options.find(
    (item) => String(item.value) === text || item.dictValue === text,
  );
}

/** 字典标签；未命中回退原始值，避免脏数据渲染成空白。 */
export function dictLabel(
  options: DictOption[],
  value?: null | number | string,
): string {
  if (value === undefined || value === null) return '';
  return findDictOption(options, value)?.label ?? String(value);
}

/** 字典 listClass 到移动端状态样式的映射（UI 框架适配层，不承载业务语义）。 */
export function dictStatusClass(listClass?: null | string): string {
  if (listClass === 'success') return 'is-success';
  if (listClass === 'danger') return 'is-danger';
  if (listClass === 'warning') return 'is-warning';
  return 'is-default';
}
