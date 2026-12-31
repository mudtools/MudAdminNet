import type { VxeGridPropTypes } from 'vxe-table';

/**
 * 总页数插槽：vxe 普通插槽渲染时没有组件 setup 上下文，无法直接调用 `useI18n`，
 * 由网格创建时（`withDefaultVxeGridOptions`）把组件内的翻译函数注入进来。
 */
export function createPageCountSlot(
  t: (key: string, params?: Record<string, unknown>) => string,
) {
  return ({ pageCount }: { pageCount: number }) =>
    t('ui.pager.totalPages', { page: pageCount });
}

/**
 * 全站统一的表格分页交互（vxe-table）。
 *
 * - Total：总条数；Sizes：每页条数切换
 * - Home / End / PrevJump / PrevPage / Number / NextPage / NextJump：页码导航
 * - PageCount：总页数（vxe 默认布局只输出裸数字，故通过 slots.pageCount 渲染「共 N 页」）
 * - FullJump：「前往 __ 页」跳转输入框
 *
 * 页面可通过 gridOptions.pagerConfig 覆盖单项；自定义 layouts 会整体覆盖本配置的 layouts。
 */
export const DEFAULT_PAGER_CONFIG: VxeGridPropTypes.PagerConfig = {
  // 默认条数
  pageSize: 10,
  background: true,
  className: 'mt-2 w-full',
  layouts: [
    'Total',
    'Sizes',
    'Home',
    'PrevJump',
    'PrevPage',
    'Number',
    'NextPage',
    'NextJump',
    'End',
    // 总页数
    'PageCount',
    // 「前往 __ 页」跳转输入框
    'FullJump',
  ],
  // 分页可选条数
  pageSizes: [10, 20, 30, 50],
  size: 'mini',
};
