import type { ID } from '@mud/contracts';

import type {
  LeaveFormValues,
  LeaveVO,
  StartWorkFlowReqData,
  WorkflowStartContext,
} from './runtime-types.js';

export const LEAVE_FLOW_CODE = 'demo_leave';

export const leaveTypeOptions = [
  { label: '病假', value: '1' },
  { label: '事假', value: '2' },
  { label: '年假', value: '3' },
  { label: '婚假', value: '4' },
  { label: '产假', value: '5' },
  { label: '其他', value: '7' },
] as const;

export function parseLeaveId(businessId?: null | string): null | string {
  const id = /^leave:(\d+)$/.exec(businessId ?? '')?.[1];
  return id && id !== '0' ? id : null;
}

export function toLeaveBusinessId(id: ID): string {
  return `leave:${String(id).trim()}`;
}

/** 服务端日历日期字段可能带时间部分，展示与比较前统一收敛为 YYYY-MM-DD */
export function normalizeCalendarDate(value?: null | string): string {
  const trimmed = (value ?? '').trim();
  const matched = /^(\d{4}-\d{2}-\d{2})(?:$|T|\s)/.exec(trimmed);
  return matched?.[1] ?? trimmed;
}

/** 按日历日期计算包含首尾两天的请假时长，避免时区和夏令时偏移。 */
export function calculateLeaveDays(
  startDate: string,
  endDate: string,
): null | number {
  const start = parseCalendarDate(startDate);
  const end = parseCalendarDate(endDate);
  if (!start || !end || end.getTime() < start.getTime()) return null;
  return Math.round((end.getTime() - start.getTime()) / 86_400_000) + 1;
}

export function buildLeaveStartRequest(
  leave: LeaveVO,
  context: WorkflowStartContext,
): StartWorkFlowReqData;
export function buildLeaveStartRequest(
  leave: LeaveVO,
  definitionId?: string,
): StartWorkFlowReqData;
export function buildLeaveStartRequest(
  leave: LeaveVO,
  contextOrDefinitionId?: string | WorkflowStartContext,
): StartWorkFlowReqData {
  const context =
    typeof contextOrDefinitionId === 'object'
      ? contextOrDefinitionId
      : undefined;
  const definitionId = (
    context?.definitionId ??
    (typeof contextOrDefinitionId === 'string'
      ? contextOrDefinitionId
      : undefined)
  )
    ?.toString()
    .trim();
  return {
    businessId: toLeaveBusinessId(leave.id),
    businessCode: leave.applyCode ?? undefined,
    businessTitle: `请假申请 ${normalizeCalendarDate(leave.startDate)}~${normalizeCalendarDate(leave.endDate)}`,
    ...(definitionId ? { definitionId } : { flowCode: LEAVE_FLOW_CODE }),
    ...(context
      ? {
          expectedRevision: context.designRevision,
          flowCode: context.flowCode || LEAVE_FLOW_CODE,
        }
      : {}),
    variables: {
      leaveDays: leave.leaveDays,
      leaveType: leave.leaveType,
    },
  };
}

export function normalizeLeaveValues(
  value: LeaveFormValues | LeaveVO,
): LeaveFormValues {
  return {
    endDate: normalizeCalendarDate(value.endDate),
    leaveDays: value.leaveDays,
    leaveType: value.leaveType,
    remark: value.remark ?? undefined,
    startDate: normalizeCalendarDate(value.startDate),
  };
}

export function getLeaveTypeLabel(value: number | string): string {
  return (
    leaveTypeOptions.find((item) => item.value === String(value))?.label ??
    String(value)
  );
}

function parseCalendarDate(value: string): Date | null {
  const match = /^(\d{4})-(\d{2})-(\d{2})$/.exec(normalizeCalendarDate(value));
  if (!match) return null;
  const year = Number(match[1]);
  const month = Number(match[2]);
  const day = Number(match[3]);
  const date = new Date(Date.UTC(year, month - 1, day));
  if (
    date.getUTCFullYear() !== year ||
    date.getUTCMonth() !== month - 1 ||
    date.getUTCDate() !== day
  ) {
    return null;
  }
  return date;
}
