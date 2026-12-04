/**
 * 分页信息 / 分页查询参数：定义在 `@mud/contracts`，这里只做汇总转出，
 * 保证管理端全部接口模块从同一处引用。
 */
export type { PageQuery, PageResult } from '@mud/contracts';

export type ID = number | string;
export type IDS = (number | string)[];

export interface BaseEntity {
  createBy?: string;
  createDept?: string;
  createTime?: string;
  updateBy?: string;
  updateTime?: string;
}

export type { SSEMessage } from '@mud/contracts/sse';
