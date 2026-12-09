/**
 * 选择器无头内核的公共契约。
 *
 * 这里刻意只依赖标准库与 `vue`：内核要被 admin / home / app 三端复用，
 * 一旦引入 `@mud/ui`、antdv 或 HTTP 契约，移动端就被挡在门外。
 */

/** 候选项：UI 只认识这一种形状，实体差异全部由数据源在映射阶段抹平。 */
export interface SelectorItem {
  /** 稳定唯一键（字符串化后的业务主键） */
  key: string;
  /** 主标签（姓名 / 文档名 / 知识库名） */
  label: string;
  /** 辅助信息（账号、手机号、分类、编码等），用于同名区分 */
  description?: string;
  /** 原始状态值，由调用方决定如何着色（如用户 0/1、文档 Published/Draft） */
  status?: string;
  /** 数据源侧判定的不可选（如已归档、已在目标库）；已选项不受此限制影响 */
  disabled?: boolean;
  /** 原始行，提交时还原业务对象 */
  raw?: unknown;
}

/** 分组树节点；由数据源提供，内核与 UI 都不假设业务语义。 */
export interface SelectorGroup {
  key: string;
  label: string;
  /** 可选图标（Iconify 名称，如 `lucide:folder-open`）；省略时由调用方决定兜底 */
  icon?: string;
  children?: SelectorGroup[];
}

/** 查询条件：`groupId` / `status` / `keyword` 必须允许同时出现。 */
export interface SelectorQuery {
  keyword?: string;
  groupId?: string;
  /**
   * 状态过滤。水合（`resolve`）不走这里：按 ID 回显必须能查到停用/归档对象。
   */
  status?: string;
  pageNum: number;
  pageSize: number;
  /** 允许范围（如授权名单）；为空表示不限制，由数据源决定是否下推给接口 */
  allowKeys?: string[];
  /** 排除范围；与 `allowKeys` 同时存在时以两个条件都满足为准 */
  excludeKeys?: string[];
}

/** 一页结果。 */
export interface SelectorPage<T extends SelectorItem = SelectorItem> {
  rows: T[];
  total: number;
}

/**
 * 数据源契约。
 *
 * `resolve` 必填而非可选：只给 ID 也能显示名称是 P0 需求，
 * 允许省略会让实现方漏掉水合并静默地把 ID 显示给用户。
 * 确实没有批量查询能力的数据源，需显式声明 `capabilities.resolve = false`，
 * 此时 `resolve` 应抛出 `SelectorUnsupportedError`，UI 渲染“无法解析”而不是 ID。
 */
export interface SelectorSource<T extends SelectorItem = SelectorItem> {
  /** 稳定标识，作为会话缓存命名空间；同一实体的多个实例共享缓存 */
  id: string;
  search(query: SelectorQuery): Promise<SelectorPage<T>>;
  resolve(keys: string[]): Promise<T[]>;
  /** 分组树；返回 undefined 表示无分组能力，UI 隐藏左栏 */
  groups?(): Promise<SelectorGroup[] | undefined>;
  /** 静态可用性（权限/环境）。false 时字段直接降级为 ID 输入 */
  available?(): boolean;
  capabilities?: { group?: boolean; resolve?: boolean };
}

/** 数据源未实现（或不允许）按 ID 解析。 */
export class SelectorUnsupportedError extends Error {
  constructor(message = 'selector source does not support resolving keys') {
    super(message);
    this.name = 'SelectorUnsupportedError';
  }
}

/** 选择模式。 */
export type SelectorMode = 'multiple' | 'single';

/** 数据源运行期状态：`degraded` 表示权限不足，字段应退化为 ID 输入。 */
export type SelectorSourceState = 'degraded' | 'ready';

export interface SelectorStoreOptions {
  pageSize?: number;
  mode?: SelectorMode;
  maxSelect?: number;
  initialKeys?: string[];
  allowKeys?: string[];
  excludeKeys?: string[];
  defaultStatus?: string;
  /** 关键词防抖（毫秒） */
  debounceMs?: number;
  /** 水合单批 key 上限 */
  hydrationBatchSize?: number;
  /** 水合并发上限 */
  hydrationConcurrency?: number;
  /** 达上限回调；用于“只提示一次”的轻提示 */
  onLimitReached?: () => void;
  /** 追加模式：翻页时把新一页拼到列表尾部（移动端触底加载） */
  append?: boolean;
  /** 判定“权限不足”以便运行期降级；默认按 HTTP 403 判断 */
  shouldDegrade?: (error: unknown) => boolean;
}
