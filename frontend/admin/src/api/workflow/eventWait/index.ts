import type { ID, PageQuery, PageResult } from '@/api/common';

import { alovaInstance } from '@/utils/http';

/** 事件等待状态码（后端 flow_event_wait.status 大写常量） */
export type EventWaitStatus =
  'CANCELLED' | 'DEAD' | 'RETRY' | 'RUNNING' | 'WAITING';

/** 事件类型（定时启动/定时捕获/定时边界/消息启动/消息捕获/消息边界） */
export type EventWaitType =
  | 'MESSAGE_BOUNDARY'
  | 'MESSAGE_CATCH'
  | 'MESSAGE_START'
  | 'TIMER_BOUNDARY'
  | 'TIMER_CATCH'
  | 'TIMER_START';

/** 事件等待记录（后端 FlowEventWaitVo） */
export interface EventWaitItem {
  id: string;
  definitionId?: string;
  flowName?: string;
  instanceId?: string;
  businessId?: string;
  nodeCode?: string;
  eventType?: string;
  eventTypeName?: string;
  eventName?: string;
  attachedTaskId?: string;
  triggerType?: string;
  triggerInterval?: string;
  nextTriggerAt?: string;
  timezone?: string;
  repeatCount?: number;
  maxRepeatCount?: number;
  status?: string;
  statusName?: string;
  retryCount?: number;
  maxRetryCount?: number;
  retryAt?: string;
  payload?: string;
  lastError?: string;
  createTime?: string;
  updateTime?: string;
}

/** 查询条件（后端 FlowEventWaitBo） */
export interface EventWaitQuery extends PageQuery {
  /** 多选，逗号分隔 */
  statuses?: string;
  /** 多选，逗号分隔 */
  eventTypes?: string;
  /** 是否只查定时类事件（默认 true） */
  timerOnly?: boolean;
  flowCode?: string;
  businessId?: string;
  nodeCode?: string;
  eventName?: string;
}

/** 分页查询事件等待记录 */
export function eventWaitList(params?: EventWaitQuery) {
  return alovaInstance.get<PageResult<EventWaitItem>>(
    '/workflow/eventWait/list',
    {
      params,
    },
  );
}

/**
 * 按同一组筛选条件统计各状态数量。
 * 后端返回 IReadOnlyDictionary<string, long>，全局 JSON 管线把 long 转成字符串。
 */
export function eventWaitSummary(params?: EventWaitQuery) {
  return alovaInstance.get<Record<string, number | string>>(
    '/workflow/eventWait/summary',
    { params },
  );
}

/** 等待记录详情 */
export function eventWaitDetail(id: ID) {
  return alovaInstance.get<EventWaitItem>(`/workflow/eventWait/${id}`);
}

/** 手动补发定时启动任务（返回新建实例 id） */
export function eventWaitTrigger(data: {
  businessId?: string;
  variables?: Record<string, any>;
  waitId: ID;
}) {
  return alovaInstance.postWithMsg<string>('/workflow/eventWait/trigger', data);
}

/** 复活已死(DEAD)等待记录 */
export function eventWaitRevive(id: ID) {
  return alovaInstance.postWithMsg<void>(`/workflow/eventWait/${id}/revive`);
}

/** 立即扫描到期定时事件（返回触发条数） */
export function eventWaitScanTimers(limit?: number) {
  return alovaInstance.post<number>('/workflow/event/timer/scan', undefined, {
    params: limit ? { limit } : undefined,
  });
}

/** 消息投递入参（实例 ID 与业务 ID 二选一，都留空时按消息启动订阅） */
export interface EventMessageBo {
  instanceId?: string;
  businessId?: string;
  payload?: string;
}

/** 投递消息事件（返回触发的实例/等待条数） */
export function eventMessageDeliver(eventName: string, data: EventMessageBo) {
  return alovaInstance.postWithMsg<number>(
    `/workflow/event/message/${encodeURIComponent(eventName)}`,
    data,
  );
}
