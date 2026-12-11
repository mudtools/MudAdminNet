/**
 * 分页信息 / 分页查询参数 / 基础主键与审计字段：定义在 `@mud/contracts`，这里只做汇总转出，
 * 保证管理端全部接口模块从同一处引用（类型本身不在本仓重复声明）。
 */
export type {
  BaseEntity,
  ID,
  IDS,
  PageQuery,
  PageResult,
} from '@mud/contracts';

export type { SSEMessage } from '@mud/contracts/sse';
