import type { FieldPermissionMode } from './model/types.js';
import type {
  FlowInfoResponse,
  FlowTaskInfo,
  WorkflowExecutionForm,
  WorkflowListItem,
  WorkflowTaskPanel,
} from './runtime-types.js';
import type { WorkflowActionAvailability } from './task-actions.js';

import { extractFormFields, parseFormRule } from './form-schema/index.js';
import {
  buildFieldPermissionMap,
  parseFieldPermissions,
} from './model/field-permission.js';
import {
  getTaskActionAvailability,
  isRunningWorkflowStatus,
} from './task-actions.js';

export interface WorkflowReadonlyField {
  key: string;
  label: string;
  mode: FieldPermissionMode;
  value: unknown;
}

export interface WorkflowReadonlyFormProjection {
  data: Record<string, unknown>;
  fields: WorkflowReadonlyField[];
  fieldPermissions: Record<string, FieldPermissionMode>;
  formName?: null | string;
  formPath?: null | string;
  invalidReason?: string;
  kind: 'business' | 'none' | 'online';
}

export interface WorkflowTimelineItemProjection {
  attachmentIds: string[];
  approverName?: null | string;
  createTime?: null | string;
  flowStatus?: null | string;
  flowStatusName?: null | string;
  id: string;
  message?: null | string;
  nodeName?: null | string;
  runDuration?: null | string;
  targetNodeName?: null | string;
}

export interface WorkflowDetailProjection {
  actions: WorkflowActionAvailability[];
  businessRoute?: null | string;
  form: WorkflowReadonlyFormProjection;
  invalidReason?: string;
  item: WorkflowListItem;
  task: FlowTaskInfo | null;
  timeline: WorkflowTimelineItemProjection[];
}

export interface WorkflowTaskCardProjection {
  applicant?: null | string;
  businessId?: null | string;
  categoryName?: null | string;
  createTime?: null | string;
  flowCode?: null | string;
  flowName: string;
  id: string;
  nodeName?: null | string;
  status: string;
  title: string;
  unread: boolean;
  updateTime?: null | string;
}

/** 业务标题中由日期时间字段带入的 ISO 时间部分收敛为日历日期，兼容历史实例 */
export function normalizeBusinessTitle(title?: null | string): string {
  return (title ?? '').replace(
    /(\d{4}-\d{2}-\d{2})T\d{2}:\d{2}:\d{2}(?:\.\d+)?/g,
    '$1',
  );
}

/** 列表卡片使用的纯投影，不依赖日期库、字典或应用渲染器。 */
export function projectWorkflowTaskCard(
  item: WorkflowListItem,
): WorkflowTaskCardProjection {
  const unread = 'ccUnread' in item && item.ccUnread === true;
  const flowName = item.flowName?.trim() || '未命名流程';
  return {
    applicant: item.createByName,
    businessId: item.businessId,
    categoryName: item.categoryName,
    createTime: item.createTime,
    flowCode: item.flowCode,
    flowName,
    id: item.id,
    nodeName: item.nodeName,
    // 展示真值在后端翻译（wf_business_status）；翻译缺失时不再本地复刻一份中文映射
    status: item.flowStatusName?.trim() || '未知状态',
    title: normalizeBusinessTitle(item.businessTitle?.trim()) || flowName,
    unread,
    updateTime: item.updateTime,
  };
}

/** 将执行接口数据归一为可序列化对象；非法 JSON 不伪造空数据。 */
export function parseWorkflowFormData(raw: unknown): Record<string, unknown> {
  if (typeof raw === 'string') {
    try {
      return asRecord(JSON.parse(raw));
    } catch {
      return {};
    }
  }
  return asRecord(raw);
}

export function normalizeFieldPermissions(
  raw: null | Record<string, string> | string | undefined,
): Record<string, FieldPermissionMode> {
  const rows =
    typeof raw === 'string'
      ? parseFieldPermissions(raw)
      : Object.entries(raw ?? {}).map(([field, mode]) => ({
          field,
          mode: normalizeFieldPermissionMode(mode),
        }));
  return buildFieldPermissionMap(rows);
}

/**
 * 从执行表单的固化 Schema 提取 path→title，供只读投影回填字段标题。
 * 解析失败返回空映射（回退技术 key），不抛错影响详情渲染。
 */
export function workflowFieldTitleMap(
  formContent?: null | string,
): Record<string, string> {
  if (!formContent?.trim()) return {};
  try {
    const map: Record<string, string> = {};
    for (const field of extractFormFields(parseFormRule(formContent))) {
      const title = field.title?.trim();
      if (title) map[field.path] = title;
    }
    return map;
  } catch {
    return {};
  }
}

export function projectWorkflowForm(
  executionForm: null | undefined | WorkflowExecutionForm,
  fallbackValues?: null | Record<string, string>,
  titleByPath?: null | Record<string, string>,
): WorkflowReadonlyFormProjection {
  const kind =
    executionForm?.form || executionForm?.data
      ? 'online'
      : fallbackValues && Object.keys(fallbackValues).length > 0
        ? 'none'
        : 'none';
  const parsed = parseWorkflowFormData(executionForm?.data);
  const data =
    Object.keys(parsed).length > 0 ? parsed : { ...(fallbackValues ?? {}) };
  const fieldPermissions = normalizeFieldPermissions(
    executionForm?.fieldPermissions,
  );
  const fields = Object.entries(data)
    .filter(([key]) => fieldPermissions[key] !== 'hidden')
    .map(([key, value]) => ({
      key,
      label: titleByPath?.[key]?.trim() || key,
      mode: fieldPermissions[key] ?? 'readonly',
      value,
    }));
  return {
    data,
    fields,
    fieldPermissions,
    formName: executionForm?.form?.formName,
    formPath: executionForm?.form?.formPath,
    kind,
  };
}

export function projectWorkflowTimeline(
  response: FlowInfoResponse | null | undefined,
): WorkflowTimelineItemProjection[] {
  return (response?.list ?? []).map((item, index) => ({
    attachmentIds: parseAttachmentIds(item.ext),
    approverName: item.approverName || item.collaborator || item.createByName,
    createTime: item.createTime,
    flowStatus: item.flowStatus,
    flowStatusName: item.flowStatusName,
    id: `${item.taskId || item.id}:${index}`,
    message: item.message,
    nodeName: item.nodeName,
    runDuration: item.runDuration,
    targetNodeName: item.targetNodeName,
  }));
}

export function projectWorkflowDetail(source: {
  executionForm?: null | WorkflowExecutionForm;
  flowInfo?: FlowInfoResponse | null;
  hasEditAccess?: boolean;
  item: WorkflowListItem;
  panel: WorkflowTaskPanel;
  taskDetail?: FlowTaskInfo | null;
  titleByPath?: null | Record<string, string>;
}): WorkflowDetailProjection {
  const { item, panel, taskDetail = null } = source;
  const task = panel === 'waiting' ? taskDetail : null;
  const formInvalidReason = getFormInvalidReason(item, source.executionForm);
  // 标题映射默认从执行表单的固化 Schema 解析，调用方可显式覆盖。
  const titleByPath =
    source.titleByPath !== undefined
      ? source.titleByPath
      : workflowFieldTitleMap(source.executionForm?.form?.formContent ?? null);
  const form = {
    ...projectWorkflowForm(source.executionForm, task?.varList, titleByPath),
    ...(formInvalidReason ? { invalidReason: formInvalidReason } : {}),
  };

  return {
    actions:
      panel === 'waiting'
        ? getTaskActionAvailability(task, source.hasEditAccess === true)
        : [],
    businessRoute: item.formPath,
    form,
    invalidReason: getTaskInvalidReason(panel, task),
    item,
    task,
    timeline: projectWorkflowTimeline(source.flowInfo),
  };
}

export function parseAttachmentIds(ext?: null | string): string[] {
  if (!ext?.trim()) return [];
  return [...new Set(ext.split(/[\s,]+/).filter(Boolean))];
}

function asRecord(value: unknown): Record<string, unknown> {
  return value && typeof value === 'object' && !Array.isArray(value)
    ? (value as Record<string, unknown>)
    : {};
}

function normalizeFieldPermissionMode(value: unknown): FieldPermissionMode {
  const mode = String(value ?? '')
    .trim()
    .toLowerCase();
  if (mode === 'hidden' || mode === 'readonly' || mode === 'required') {
    return mode;
  }
  return 'editable';
}

function getTaskInvalidReason(
  panel: WorkflowTaskPanel,
  task: FlowTaskInfo | null,
): string | undefined {
  if (panel !== 'waiting') return undefined;
  if (!task) return '任务详情未加载或已失效';
  if (task.invalidReason) return task.invalidReason;
  if (!isRunningWorkflowStatus(task.flowStatus)) return '流程已结束或失效';
  if (task.claimable) return '当前任务待认领';
  return undefined;
}

function getFormInvalidReason(
  item: WorkflowListItem,
  executionForm?: null | WorkflowExecutionForm,
): string | undefined {
  if (item.formCustom !== 'Y') return undefined;
  if (!executionForm?.form?.formContent) {
    return '在线表单未加载或已失效；当前仅展示流程数据快照。';
  }
  return undefined;
}
