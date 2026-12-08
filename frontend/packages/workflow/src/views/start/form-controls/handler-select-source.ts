import type {
  SelectorGroup,
  SelectorItem,
  SelectorPage,
  SelectorQuery,
  SelectorSource,
} from '@mud/selectors';

import type {
  WorkflowHandlerGroup,
  WorkflowHandlerInfo,
} from '../../../core/index.js';
import type { WorkflowFormRuntimeApi } from '../../api.js';

/** 运行期表单只支持用户/部门两种办理人，与后端 HandlerQueryBo 口径一致。 */
export type WorkflowHandlerType = '用户' | '部门';

/**
 * 缓存按办理人类型隔离：同一个数字 id 在用户与部门下是不同对象，
 * 共用缓存会出现“选部门填出用户名”的串味。
 */
export function handlerSelectorSourceId(handlerType: string): string {
  return `workflow-handler:${handlerType}`;
}

function toItem(row: WorkflowHandlerInfo): SelectorItem {
  return {
    key: row.storageId,
    label: row.handlerName || row.handlerCode || row.storageId,
    description: row.groupName ?? undefined,
    raw: row,
  };
}

/**
 * 工作流办理人数据源。
 *
 * - 列表走 `/workflow/designer/handler-result`：分页、部门树一次返回；
 * - 回显走 `/workflow/designer/handler-feedback`；
 * - 权限为登录 + ClientAccess（普通业务用户即可用，不要求 system:user:list），
 *   静态声明可用，运行期 403 由内核统一降级。
 */
export function createHandlerSelectorSource(
  formApi: null | WorkflowFormRuntimeApi,
  handlerType: WorkflowHandlerType,
): SelectorSource {
  /** 部门树只在首次打开时拉一次，后续复用列表接口带回的那份。 */
  let cachedGroups: undefined | WorkflowHandlerGroup[];

  async function loadGroups(): Promise<SelectorGroup[]> {
    if (cachedGroups) {
      return cachedGroups;
    }
    if (!formApi) {
      return [];
    }
    const page = await formApi.searchHandlers({
      handlerType,
      pageNum: 1,
      pageSize: 1,
    });
    cachedGroups = page.groups ?? [];
    return cachedGroups;
  }

  return {
    available: () => Boolean(formApi),
    capabilities: { group: true, resolve: true },
    async groups() {
      return await loadGroups();
    },
    id: handlerSelectorSourceId(handlerType),
    async resolve(keys) {
      if (keys.length === 0 || !formApi) {
        return [];
      }
      const rows = await formApi.resolveHandlers(keys);
      return rows.map(toItem);
    },
    async search(query: SelectorQuery): Promise<SelectorPage> {
      if (!formApi) {
        return { rows: [], total: 0 };
      }
      const page = await formApi.searchHandlers({
        groupId: query.groupId,
        handlerName: query.keyword,
        handlerType,
        pageNum: query.pageNum,
        pageSize: query.pageSize,
      });
      if (page.groups?.length) {
        cachedGroups = page.groups;
      }
      return {
        rows: (page.rows ?? []).map(toItem),
        total: page.total ?? 0,
      };
    },
  };
}
