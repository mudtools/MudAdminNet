/**
 * 设计器数据契约：与后端 MudAdmin.Modules.Workflow/Dtos 的 DefJson / WarmFlowDesignerDtos 1:1（camelCase）。
 * 契约红线见 docs/specs/workflow-dingtalk-refactor/spec.md §2：coordinate / ext / @@ 分隔符等格式不可破坏。
 */

/** 流程定义 JSON（源 warm-flow DefJson） */
/** 流程表单（表单库契约见 api/workflow/form/model.d.ts） */
import type { FlowFormVo } from '../form/model';

export interface DefJson {
  /** 雪花 ID 在接口中以字符串返回（LongToStringConverter），避免 JS 精度丢失 */
  id?: null | number | string;
  flowCode?: string;
  flowName?: string;
  /** 设计器模型（当前仅 MIMIC；CLASSICS 经典画布已移除） */
  modelValue?: string;
  category?: string;
  version?: string;
  /** 0未发布 1已发布 9已失效 */
  isPublish?: number;
  /** Y是 N否 */
  formCustom?: string;
  formPath?: string;
  listenerType?: string;
  listenerPath?: string;
  ext?: string;
  createBy?: string;
  updateBy?: string;
  nodeList: NodeJson[];
  /** 仅流程图接口返回 */
  instance?: unknown;
  /** 仅流程图接口返回：未办理/待办理/已办理 三原色 */
  chartStatusColor?: string[];
  /** 仅流程图接口返回 */
  topTextShow?: boolean;
  /** 仅设计器 query-def 返回 */
  categoryList?: TreeVo[];
  /** 仅设计器 query-def 返回；来自表单库已发布表单（在线表单绑定下拉） */
  formPathList?: TreeVo[];
  /** 仅流程图接口返回 */
  topText?: string;
}

/** 流程节点 JSON（源 warm-flow NodeJson） */
export interface NodeJson {
  /** 0开始 1中间 2结束 3互斥网关 4并行网关 5包容网关 */
  nodeType?: number;
  nodeCode?: string;
  nodeName?: string;
  /** 办理人表达式，多个用 @@ 隔开 */
  permissionFlag?: string;
  nodeRatio?: string;
  coordinate?: string;
  anyNodeSkip?: string;
  listenerType?: string;
  listenerPath?: string;
  formCustom?: string;
  formPath?: string;
  /** [{code,value}] JSON 字符串 */
  ext?: string;
  eventType?: string;
  eventName?: string;
  attachedToNodeCode?: string;
  interrupting?: string;
  createBy?: string;
  updateBy?: string;
  skipList: SkipJson[];
  /** 仅流程图接口返回：0未办理 1待办理 2已办理 */
  status?: number;
  /** 仅流程图接口返回 */
  promptContent?: PromptContentVo;
}

/** 流程图悬浮提示 */
export interface PromptContentVo {
  info: PromptInfoItemVo[];
}

export interface PromptInfoItemVo {
  prefix?: string;
  content?: string;
}

/** 节点跳转 JSON（源 warm-flow SkipJson） */
export interface SkipJson {
  nowNodeCode?: string;
  nextNodeCode?: string;
  skipName?: string;
  /** PASS审批通过 REJECT退回 */
  skipType?: string;
  skipCondition?: string;
  coordinate?: string;
  createBy?: string;
  updateBy?: string;
}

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

/** 树节点 */
export interface TreeVo {
  id?: string;
  name?: string;
  parentId?: string;
  children: TreeVo[];
}

/** 下拉字典项 */
export interface DictVo {
  label?: string;
  value?: string;
  childList?: DictVo[];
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

export type { FlowFormVo };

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
