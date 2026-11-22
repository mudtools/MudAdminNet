export type ID = number | string;
export type IDS = (number | string)[];

export interface BaseEntity {
  createBy?: string;
  createDept?: string;
  createTime?: string;
  updateBy?: string;
  updateTime?: string;
}

/**
 * 分页信息
 * @param rows 结果集
 * @param total 总数
 */
export interface PageResult<T = any> {
  rows: T[];
  total: number;
}

/**
 * 分页查询参数
 *
 * 排序支持的用法如下:
 * {isAsc:"asc",orderByColumn:"id"} order by id asc
 * {isAsc:"asc",orderByColumn:"id,createTime"} order by id asc,create_time asc
 * {isAsc:"desc",orderByColumn:"id,createTime"} order by id desc,create_time desc
 * {isAsc:"asc,desc",orderByColumn:"id,createTime"} order by id asc,create_time desc
 *
 * @param pageNum 当前页
 * @param pageSize 每页大小
 * @param orderByColumn 排序字段
 * @param isAsc 是否升序
 */
export interface PageQuery {
  isAsc?: string;
  orderByColumn?: string;
  pageNum?: number;
  pageSize?: number;
  [key: string]: any;
}

/**
 * SSE消息  通用响应
 */
export interface SSEMessage<T = any> {
  data?: T;
  message: string;
  messageId: string;
  /** 跳转路径 */
  path?: string;
  /**
   * 消息标题（服务端分组名，如「系统消息」）。
   * 未落库的一次性提示（登录欢迎语、LLM 流式回复）不带该字段，前端回退到统一的「消息」。
   */
  title?: string;
  /** 消息来源：`llm` 为后端 `PushSource.Llm` 常量，当前无生产者，前瞻补齐 */
  source: 'backend' | 'llm' | 'notice' | 'workflow';
  timestamp: number;
  /**
   * - message 普通消息
   * - notice 通知公告
   * - llm 大模型消息（不落库，前端归入「消息」分组）
   */
  type: 'llm' | 'message' | 'notice';
}
