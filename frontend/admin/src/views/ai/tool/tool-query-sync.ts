import type {
  LocationQueryRaw,
  RouteLocationNormalizedLoaded,
  Router,
} from 'vue-router';

import type { ToolFilterState } from './tool-filter';

import { toolFiltersToQuery } from './tool-filter';

const FILTER_QUERY_KEYS = ['category', 'grantState', 'keyword'];

/** 写回筛选到地址栏：保留无关 query 键、默认值不写入，替换历史记录 */
export function replaceFilterQuery(
  route: Pick<RouteLocationNormalizedLoaded, 'path' | 'query'>,
  router: Pick<Router, 'replace'>,
  next: ToolFilterState,
) {
  const query: LocationQueryRaw = {};
  for (const [key, value] of Object.entries(route.query)) {
    if (!FILTER_QUERY_KEYS.includes(key)) {
      query[key] = value;
    }
  }
  void router.replace({
    path: route.path,
    query: { ...query, ...toolFiltersToQuery(next) },
  });
}
