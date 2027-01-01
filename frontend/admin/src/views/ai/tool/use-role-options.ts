import type {
  AiToolRoleGrantItem,
  AiToolRoleOption,
} from '@/api/ai/tool/model';
import type { ID } from '@/api/common';

import { computed, onBeforeUnmount, ref } from 'vue';

import { getAiToolRoleOptions } from '@/api/ai/tool';

export const ROLE_PAGE_SIZE = 20;
export const ROLE_SEARCH_DEBOUNCE_MS = 250;

export interface RoleSelectOption {
  label: string;
  value: ID;
}

/**
 * 合并下拉选项：当前搜索结果 + 已加载缓存中的已选角色。
 * 翻页/搜索替换选项列表时，已选角色的标签不会退化成裸 ID。
 */
export function mergeRoleSelectOptions(
  current: AiToolRoleOption[],
  known: Map<string, AiToolRoleOption>,
  selectedIds: ID[] = [],
): RoleSelectOption[] {
  const seen = new Set<string>();
  const result: RoleSelectOption[] = [];
  for (const role of current) {
    const key = String(role.id);
    if (seen.has(key)) {
      continue;
    }
    seen.add(key);
    result.push({ label: role.name, value: role.id });
  }
  for (const id of selectedIds) {
    const key = String(id);
    if (seen.has(key)) {
      continue;
    }
    seen.add(key);
    result.push({ label: known.get(key)?.name ?? key, value: id });
  }
  return result;
}

/**
 * 可授权角色分页搜索：请求序号丢弃过期响应，本地缓存已加载角色。
 * 同一实例同时服务下拉选择、角色批量配置列表与名称解析。
 */
export function useRoleOptions(onError?: (error: unknown) => void) {
  const roles = ref<AiToolRoleOption[]>([]);
  const total = ref(0);
  const pageNum = ref(0);
  const loading = ref(false);
  const loadingMore = ref(false);
  const keyword = ref('');
  const known = ref<Map<string, AiToolRoleOption>>(new Map());
  let seq = 0;
  let timer: ReturnType<typeof setTimeout> | undefined;

  function remember(items: AiToolRoleOption[]) {
    if (items.length === 0) {
      return;
    }
    const next = new Map(known.value);
    for (const item of items) {
      next.set(String(item.id), item);
    }
    known.value = next;
  }

  /** 写入工具授权明细里的角色名，供未出现在搜索结果中的既有授权显示名称 */
  function rememberGrants(grants: AiToolRoleGrantItem[] = []) {
    const next = new Map(known.value);
    for (const grant of grants) {
      if (grant.roleName && !next.has(String(grant.roleId))) {
        next.set(String(grant.roleId), {
          code: null,
          id: grant.roleId,
          name: grant.roleName,
        });
      }
    }
    known.value = next;
  }

  async function load(targetPage: number, append: boolean) {
    const current = ++seq;
    if (append) {
      loadingMore.value = true;
    } else {
      loading.value = true;
    }
    try {
      const result = await getAiToolRoleOptions({
        keyword: keyword.value.trim() || undefined,
        pageNum: targetPage,
        pageSize: ROLE_PAGE_SIZE,
      });
      if (current !== seq) {
        return;
      }
      const rows = result?.rows ?? [];
      remember(rows);
      roles.value = append ? [...roles.value, ...rows] : rows;
      total.value = Number(result?.total ?? roles.value.length);
      pageNum.value = targetPage;
    } catch (caught) {
      if (current === seq) {
        onError?.(caught);
      }
    } finally {
      if (current === seq) {
        loading.value = false;
        loadingMore.value = false;
      }
    }
  }

  function reload() {
    cancelPendingSearch();
    keyword.value = '';
    return load(1, false);
  }

  function search(next: string) {
    keyword.value = next;
    if (timer) {
      clearTimeout(timer);
    }
    timer = setTimeout(() => {
      timer = undefined;
      void load(1, false);
    }, ROLE_SEARCH_DEBOUNCE_MS);
  }

  function loadMore() {
    if (
      loading.value ||
      loadingMore.value ||
      roles.value.length >= total.value
    ) {
      return Promise.resolve();
    }
    return load(pageNum.value + 1, true);
  }

  function cancelPendingSearch() {
    if (timer) {
      clearTimeout(timer);
      timer = undefined;
    }
  }

  function nameOf(id: ID) {
    return known.value.get(String(id))?.name ?? `#${id}`;
  }

  const hasMore = computed(() => roles.value.length < total.value);

  onBeforeUnmount(cancelPendingSearch);

  return {
    cancelPendingSearch,
    hasMore,
    keyword,
    known,
    loadMore,
    loading,
    loadingMore,
    nameOf,
    reload,
    remember,
    rememberGrants,
    roles,
    search,
    total,
  };
}
