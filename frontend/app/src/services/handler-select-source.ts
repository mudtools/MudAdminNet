/**
 * 移动端办理人选择数据源：把 `handler-result` / `handler-feedback`
 * 适配成 `@mud/selectors` 的数据源契约。
 *
 * - 与 PC 端（workflow 包）同一口径：用户为纯 id，部门为 `dept:<id>`；
 * - 分页与分组树一次返回，缓存按类型隔离，避免用户/部门同名 id 串味；
 * - 名称水合统一交给内核缓存（`hydrateSelectorItems`），这里不另建命中缓存。
 */

import type { MobileApi } from '@/api/client';
import type {
  SelectorGroup,
  SelectorItem,
  SelectorPage,
  SelectorQuery,
  SelectorSource,
} from '@mud/selectors';
import type { WorkflowHandlerInfo } from '@mud/workflow/core';

/** 运行期表单只支持用户/部门两种办理人，与后端 HandlerQueryBo 口径一致。 */
// i18n-ignore 后端办理人类型枚举值
export type AppHandlerSelectorType = '用户' | '部门';

export type AppHandlerSelectorSource = SelectorSource & {
  groups(): Promise<SelectorGroup[]>;
};

function toItem(row: WorkflowHandlerInfo): SelectorItem {
  return {
    key: row.storageId,
    label: row.handlerName || row.handlerCode || row.storageId,
    description: row.groupName ?? undefined,
    raw: row,
  };
}

export function createAppHandlerSelectorSource(
  api: MobileApi,
  handlerType: AppHandlerSelectorType,
): AppHandlerSelectorSource {
  let cachedGroups: SelectorGroup[] | undefined;

  async function loadGroups(): Promise<SelectorGroup[]> {
    if (cachedGroups) {
      return cachedGroups;
    }
    const page = await api.formHandlerOptions({
      handlerType,
      pageNum: 1,
      pageSize: 1,
    });
    cachedGroups = page.groups ?? [];
    return cachedGroups;
  }

  return {
    available: () => true,
    capabilities: { group: true, resolve: true },
    async groups() {
      return await loadGroups();
    },
    id: `app-workflow-handler:${handlerType}`,
    async resolve(keys) {
      if (keys.length === 0) {
        return [];
      }
      const rows = await api.formHandlerFeedback(keys);
      return rows.map(toItem);
    },
    async search(query: SelectorQuery): Promise<SelectorPage> {
      const page = await api.formHandlerOptions({
        groupId: query.groupId,
        handlerName: query.keyword,
        handlerType,
        pageNum: query.pageNum,
        pageSize: query.pageSize,
      });
      if (page.groups?.length) {
        cachedGroups = page.groups;
      }
      return { rows: page.rows.map(toItem), total: page.total };
    },
  };
}
