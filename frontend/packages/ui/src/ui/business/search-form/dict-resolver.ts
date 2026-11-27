import type { DictOption } from '@mud/stores';

import type { InjectionKey } from 'vue';

import { inject } from 'vue';

import { useDictStore } from '@mud/stores';

/**
 * 字典选项取数器。
 *
 * 共享包不能 import 应用 API，因此「触发请求」的职责由应用在 bootstrap 注入；
 * 未注入时退化为直接读取 `@mud/stores` 的 dict store 缓存（只读，不取数）。
 */
export type DictOptionsResolver = (dictName: string) => DictOption[];

export const dictOptionsResolverKey: InjectionKey<DictOptionsResolver> = Symbol(
  'mud-dict-options-resolver',
);

export function useDictOptionsResolver(): DictOptionsResolver {
  const injected = inject(dictOptionsResolverKey, null);
  if (injected) {
    return injected;
  }
  // 懒取 store：避免在无 pinia 的单元测试/SSR 场景下 setup 阶段直接抛错
  let dictStore: ReturnType<typeof useDictStore> | undefined;
  return (dictName: string) => {
    dictStore ??= useDictStore();
    return dictStore.getDictOptions(dictName);
  };
}
