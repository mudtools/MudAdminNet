import type { WorkflowItemBase } from '@mud/contracts';

export type MudId = number | string;

export interface PageResult<T> {
  rows: T[];
  total: number;
}

export interface PageQuery {
  pageNum: number;
  pageSize: number;
}

export type TaskKind = 'copy' | 'done' | 'wait';
export type TaskActionType = 'approve' | 'reject' | 'transfer';

export interface WorkflowTaskRecord extends WorkflowItemBase {
  assigneeNames?: null | string;
  buttonList?: null | string[];
  ccUnread?: boolean;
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
  label: string;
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
  fieldPermissions?: Record<string, 'editable' | 'hidden' | 'readonly'>;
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
  fieldPermissions: Record<string, 'editable' | 'hidden' | 'readonly'>;
  formCustom?: null | string;
  formPath?: null | string;
  formSections: MobileFormSection[];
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
  deviceType: string;
  ipaddr: string;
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
  pushToken?: string;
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
