import type { FlowHisTaskInfo } from '../task/model';

/** FlowInstanceVo：流程实例详情与「我发起的」列表。 */
export interface FlowInstanceInfo {
  id: string;
  createTime?: null | string;
  updateTime?: null | string;
  delFlag?: null | string;
  definitionId: string;
  flowName?: null | string;
  flowCode?: null | string;
  businessId?: null | string;
  nodeType: number;
  nodeCode?: null | string;
  nodeName?: null | string;
  variable?: null | string;
  flowStatus?: null | string;
  flowStatusName?: null | string;
  activityStatus: number;
  formCustom?: null | string;
  formPath?: null | string;
  formName?: null | string;
  ext?: null | string;
  version?: null | string;
  createBy?: null | string;
  createByName?: null | string;
  category?: null | string;
  categoryName?: null | string;
  businessCode?: null | string;
  businessTitle?: null | string;
  currentTaskIds: string[];
}

/** 办理轨迹接口直接返回 FlowHisTaskVo 数组。 */
export type Flow = FlowHisTaskInfo;

export interface FlowInfoResponse {
  instanceId: string;
  list: FlowHisTaskInfo[];
}

/** 实例列表「表单」筛选选项（值为 flow_form.id 字符串） */
export interface FlowFormOption {
  formPath: string;
  formName?: string;
}

export interface FlowMigrateInfo {
  definitionId: string;
  definitionVersion?: string;
  flowCode?: string;
  instanceId: string;
  nodes: FlowMigrateNode[];
  versions: FlowMigrateVersion[];
}

export interface FlowMigrateNode {
  nodeCode: string;
  nodeName?: string;
}

export interface FlowMigrateVersion {
  definitionId: string;
  flowName?: string;
  nodes: FlowMigrateNode[];
  version?: string;
}

export interface FlowMigrateReqData {
  instanceId: string;
  message?: string;
  nodeMapping?: Record<string, string>;
  targetDefinitionId: string;
}

export interface FlowInstanceVariableResp {
  variable?: null | string;
  variableList: {
    key: string;
    value: any;
  }[];
}
