import type { PageQuery } from '@/api/common';

export interface OperationLog {
  operId: string;
  title?: string;
  businessType: number;
  method?: string;
  requestMethod?: string;
  operatorType?: number;
  operName?: string;
  deptName?: string;
  operUrl?: string;
  operIp?: string;
  operLocation?: string;
  operParam?: string;
  jsonResult?: string;
  /** 操作状态（0 正常 / 1 失败） */
  status: number;
  errorMsg?: string;
  operTime?: string;
  costTime: number;
  /** 细粒度动作名（如"重置密码"） */
  action?: string;
  /** 目标对象类型 */
  targetType?: string;
  /** 目标对象标识 */
  targetId?: string;
  /** C 追踪 ID（与 api 日志的 TraceId 同源） */
  traceId?: string;
  /** 来源终端（客户端标识） */
  clientKey?: string;
  /** 设备类型 */
  deviceType?: string;
  /** 浏览器 */
  browser?: string;
  /** 操作系统 */
  os?: string;
}

/** 操作日志查询 / 导出参数（与后端 SysOperLogBo 对齐） */
export interface OperationLogQuery extends PageQuery {
  /** 操作动作（模糊） */
  action?: string;
  /** 操作类型 */
  businessType?: number;
  /** 来源终端 */
  clientKey?: string;
  /** 设备类型 */
  deviceType?: string;
  /** 关键词（模块/操作人/IP/URL，至少 2 字符） */
  keyword?: string;
  /** 操作 IP */
  operIp?: string;
  /** 操作人员 */
  operName?: string;
  /** 操作时间区间（半开 [beginTime, endTime)） */
  params?: { beginTime?: string; endTime?: string };
  /** 操作状态（0 正常 / 1 失败） */
  status?: number;
  /** 精确追踪 ID */
  traceId?: string;
}
