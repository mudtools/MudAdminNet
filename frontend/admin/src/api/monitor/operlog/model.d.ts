export interface OperationLog {
  operId: string;
  title: string;
  businessType: string;
  businessTypes?: any;
  method: string;
  requestMethod: string;
  operatorType: number;
  operName: string;
  deptName: string;
  operUrl: string;
  operIp: string;
  operLocation: string;
  operParam: string;
  jsonResult: string;
  status: string;
  errorMsg: string;
  operTime: string;
  costTime: number;
  /** 细粒度动作名（如"重置密码"） */
  action?: string;
  /** 目标对象类型 */
  targetType?: string;
  /** 目标对象标识 */
  targetId?: string;
  /** W3C 追踪 ID（与 api 日志的 TraceId 同源） */
  traceId?: string;
}
