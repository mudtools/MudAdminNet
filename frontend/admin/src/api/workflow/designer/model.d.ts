/**
 * 设计器数据契约：与后端 MudAdmin.Modules.Workflow/Dtos 的 DefJson / DesignerDtos 1:1（camelCase）。
 * 契约红线见 docs/specs/workflow-dingtalk-refactor/spec.md §2：coordinate / ext / @@ 分隔符等格式不可破坏。
 */

import type { FlowFormVo, TreeVo } from '@mud/contracts/workflow';

export type {
  DefJson,
  DesignerSaveBo,
  DesignerSaveFormBo,
  DesignerSaveVo,
  DesignerValidationVo,
  FlowFormVo,
  NodeJson,
  PromptContentVo,
  PromptInfoItemVo,
  SkipJson,
  TreeVo,
} from '@mud/contracts/workflow';

/** 办理人列表查询参数 */
export interface HandlerQueryBo {
  handlerCode?: string;
  handlerName?: string;
  handlerType?: string;
  groupId?: string;
  pageNum?: number;
  pageSize?: number;
}

/** 设计器分页（total/rows） */
export interface FlowPageVo<T> {
  total: number;
  rows: T[];
}

/** 办理人条目 */
export interface HandlerAuthVo {
  storageId?: string;
  handlerCode?: string;
  handlerName?: null | string;
  groupName?: string;
  createTime?: string;
}

/** 办理人选择结果 */
export interface HandlerSelectVo {
  handlerAuths: FlowPageVo<HandlerAuthVo>;
  treeSelections: TreeVo[];
}

/** 办理人名称回显 */
export interface HandlerFeedBackVo {
  storageId: string;
  handlerName?: null | string;
}

/** 节点扩展属性页签 */
export interface NodeExtVo {
  code?: string;
  name?: string;
  desc?: string;
  /** 1基础设置 2新页签 */
  type: number;
  childs: ChildNodeVo[];
}

/** 节点扩展项 */
export interface ChildNodeVo {
  code?: string;
  desc?: string;
  label?: string;
  /** 1输入框 2文本域 3下拉框 4选择框 5用户选择器 */
  type: number;
  must: boolean;
  multiple: boolean;
  dict?: DictItemVo[];
}

export interface DictItemVo {
  label: string;
  value: string;
  selected: boolean;
}

/** 监听器下拉项 */
export interface ListenerVo {
  type?: string;
  path?: string;
  description?: string;
}

/** 表单执行视图 */
export interface FlowExecuteVo {
  form?: FlowFormVo | null;
  data?: unknown;
  /** 节点类型（用于业务表单/在线表单外的只读提示） */
  nodeKind?: string;
  /** 字段级权限：{ 字段键: 'hidden' | 'readonly' | 'editable' } */
  fieldPermissions?: Record<string, string>;
}

/** 办理执行入参（query 部分） */
export interface ExecuteHandleQuery {
  /** 任务 id（雪花 id 超出 Number 安全整数范围，必须按字符串传递） */
  taskId: string;
  skipType?: string;
  message?: string;
  nodeCode?: string;
}

/** 办理执行入参（body 部分）：在线表单数据 + 办理扩展 */
export interface ExecuteHandleBody {
  formData?: Record<string, any>;
  fileId?: string;
  flowCopyList?: { userId: string; userName?: string }[];
  assigneeMap?: Record<string, string>;
  messageType?: string[];
  notice?: string;
}
