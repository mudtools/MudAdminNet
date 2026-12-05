import type { WorkflowItemBase } from '@mud/contracts';

export type TaskKind = 'copy' | 'done' | 'wait';
/** 服务端动作编码（与 MobileTaskActionVo.Code 一一对应）；动作缺席即不可用。 */
export type TaskActionType =
  | 'addSignature'
  | 'approve'
  | 'claim'
  | 'reductionSignature'
  | 'reject'
  | 'transfer';
export type SignatureActionType = 'addSignature' | 'reductionSignature';

export interface WorkflowTaskRecord extends WorkflowItemBase {
  assigneeNames?: null | string;
  buttonList?: null | string[];
  ccUnread?: boolean;
  /** 服务端移动投影的抄送未读字段（与列表 ccUnread 同义，字段名以服务端为准） */
  unread?: boolean;
  /** 抄送已读接口需要的历史任务 id；缺失时回退到任务 id */
  hisTaskId?: null | string;
  instanceId?: string;
  message?: null | string;
  taskId?: string;
}

export interface MobileAttachment {
  id: string;
  name: string;
  size?: number;
  url: string;
}

export interface MobileFormField {
  label: string;
  value: unknown;
}

export interface MobileFormSection {
  title?: string;
  fields: MobileFormField[];
}

export interface MobileTimelineItem {
  action: string;
  actor: string;
  comment?: string;
  time: string;
}

export interface MobileTransferTarget {
  userId: string;
  userName: string;
}

export interface MobileTaskAction {
  code: string;
  /** 服务端判定该动作可用；actions 只收录可用动作，显式 false 时前端不渲染 */
  enabled?: boolean;
  label: string;
  /** 提交该动作必须携带的字段：userId 单选、userIds 多选；为空表示直接提交 */
  requiredFields?: string[];
  targets?: MobileTransferTarget[];
  type: TaskActionType;
}

export interface MobileTaskSummary {
  businessId?: null | string;
  createByName?: null | string;
  createTime?: null | string;
  flowName: string;
  id: string;
  instanceId: string;
  nodeName: string;
  title: string;
  unread: boolean;
}

export interface MobileTaskPage {
  items: MobileTaskSummary[];
  pageNum: number;
  pageSize: number;
  total: number;
}

/** 服务端移动投影；不包含设计器节点、表单 schema 或 PC 按钮权限。 */
export interface MobileTaskDetailPayload extends Omit<
  WorkflowTaskRecord,
  'version'
> {
  actions?: MobileTaskAction[];
  attachments?: MobileAttachment[];
  availableActions?: MobileTaskAction[];
  formSections?: MobileFormSection[];
  formValues?: Record<string, unknown>;
  instanceId: string;
  invalidReason?: null | string;
  readOnly?: boolean;
  timeline?: MobileTimelineItem[];
  version: number;
}

export interface MobileTaskDetail extends MobileTaskSummary {
  actions: MobileTaskAction[];
  attachments: MobileAttachment[];
  formCustom?: null | string;
  formPath?: null | string;
  formSections: MobileFormSection[];
  hisTaskId?: null | string;
  invalidReason?: null | string;
  readOnly: boolean;
  timeline: MobileTimelineItem[];
  version: number;
}

export interface MobileTaskDecision {
  action: 'approve' | 'reject';
  expectedVersion: number;
  formCustom?: null | string;
  formPath?: null | string;
  idempotencyKey: string;
  message?: string;
  taskId: string;
}

export interface MobileTaskTransfer {
  expectedVersion: number;
  idempotencyKey: string;
  message?: string;
  targetUserId: string;
  taskId: string;
}

export interface MobileTaskClaim {
  expectedVersion: number;
  idempotencyKey: string;
  taskId: string;
}

export interface MobileTaskSignature {
  expectedVersion: number;
  idempotencyKey: string;
  message?: string;
  operation: SignatureActionType;
  targetUserIds: string[];
  taskId: string;
}

export interface MobileTaskActionResult {
  message: string;
  replayed: boolean;
}

export type MessageCategory = 'notice' | 'system' | 'workflow';

export interface MobileMessage {
  category: MessageCategory;
  content: string;
  createTime: string;
  isRead: boolean;
  message: string;
  messageId: string;
  path?: null | string;
  title: string;
  type: string;
}

export interface MobileMessagePage {
  hasMore: boolean;
  items: MobileMessage[];
  unreadCount: number;
}

export interface OnlineDevice {
  browser: string;
  clientKey: string;
  deptName: string;
  /** 会话快照里的设备实例标识；旧会话未上报时为空 */
  deviceId?: null | string;
  deviceType: string;
  ipaddr: string;
  /** 服务端判定的「当前请求所在会话」；旧服务端不返回该字段 */
  isCurrent?: boolean;
  loginLocation: string;
  loginTime: number | string;
  os: string;
  tokenId: string;
  userName: string;
}

export interface DeviceDescriptor {
  appVersion: string;
  deviceId: string;
  deviceName: string;
  deviceType: 'app';
  osName: string;
  osVersion: string;
}

export type PushPlatform = 'android' | 'ios';

export interface PushTokenPayload {
  appVersion?: string;
  deviceId: string;
  deviceName?: string;
  osName?: string;
  osVersion?: string;
  platform: PushPlatform;
  pushToken: string;
}

export interface CaptchaResponse {
  captchaEnabled: boolean;
  img: string;
  uuid: string;
}
