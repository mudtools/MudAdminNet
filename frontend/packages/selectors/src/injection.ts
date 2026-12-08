import type { InjectionKey } from 'vue';

import type { SelectorSource } from './types.js';

import { inject, provide } from 'vue';

/** 应用内登记的数据源名；新增实体（岗位、角色）在这里扩一行即可。 */
export type SelectorSourceName = 'document' | 'handler' | 'knowledge' | 'user';

export type SelectorSourceMap = Partial<
  Record<SelectorSourceName, SelectorSource>
>;

const selectorSourcesKey: InjectionKey<SelectorSourceMap> = Symbol(
  'mud-selector-sources',
);

/**
 * 在应用组合根注入数据源。
 *
 * 数据源必须由各端注入而不是内核内置：共享包禁止硬编码业务路由，
 * 且同一实体在三端的接口与权限完全不同（admin 走 `/system/user/list`，
 * app 只能走工作流 handler 接口）。
 */
export function provideSelectorSources(sources: SelectorSourceMap) {
  provide(selectorSourcesKey, sources);
}

/** 取注入的数据源；组件也可用 props 直接覆盖，两者优先级由调用方决定。 */
export function useSelectorSource(
  name: SelectorSourceName,
): SelectorSource | undefined {
  return inject(selectorSourcesKey, undefined)?.[name];
}
