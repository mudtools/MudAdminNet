import type { LocationQuery, LocationQueryRaw } from 'vue-router';

/** 读取业务主键：统一兼容 query 的字符串/数组两种形态。 */
export function readBusinessId(query: LocationQuery): string {
  const value = query.businessId;
  if (Array.isArray(value)) {
    return typeof value[0] === 'string' ? value[0] : '';
  }
  return typeof value === 'string' ? value : '';
}

/** 移除 businessId，保留其余 query（用于打开弹窗后清理地址栏）。 */
export function withoutBusinessId(query: LocationQuery): LocationQueryRaw {
  const { businessId: _businessId, ...rest } = query;
  return rest;
}

/** 请假业务主键格式为 leave:{id}，返回字符串 id（避免雪花 ID 精度丢失）；非法格式返回 null。 */
export function parseLeaveId(businessId: string): null | string {
  const id = /^leave:(\d+)$/.exec(businessId)?.[1];
  return id && id !== '0' ? id : null;
}

/** 流程实例以 leave:{id} 关联请假单，前端调用流程端点前统一由此生成业务主键。 */
export function toLeaveBusinessId(id: number | string): string {
  return `leave:${id}`;
}
