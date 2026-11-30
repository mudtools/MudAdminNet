import { cn } from '@mud/foundation';

/**
 * 查询区栅格类。
 *
 * 语义钩子类 `table-search-grid` 供 `styles/antdv-next/index.css` 定位本搜索表单；
 * 行列间距统一由 grid gap 提供（FormItem 默认下 margin 的清除见该样式规则）。
 *
 * 保留历史拼写 `tableSeachClass`（原文如此），避免大范围改动调用方。
 */
export const tableSeachClass = cn(
  'table-search-grid',
  'grid grid-cols-1 md:grid-cols-2 lg:grid-cols-3 xl:grid-cols-4',
  'gap-x-4 gap-y-6',
);

/** 语义别名，新代码可用该名称 */
export const tableSearchClass = tableSeachClass;
