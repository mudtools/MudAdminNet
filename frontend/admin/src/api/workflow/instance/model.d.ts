export interface Flow {
  id: string;
  createTime: string;
  updateTime: string;
  delFlag: string;
  definitionId: string;
  flowName?: any;
  instanceId: string;
  taskId: string;
  cooperateType: number;
  cooperateTypeName: string;
  businessId?: any;
  nodeCode: string;
  nodeName: string;
  nodeType: number;
  targetNodeCode: string;
  targetNodeName: string;
  approver: string;
  approveName: string;
  /** .NET 端审批人姓名字段（flowHisTaskList 返回 approverName） */
  approverName?: string;
  collaborator?: any;
  permissionList?: any;
  skipType: string;
  flowStatus: string;
  flowTaskStatus?: any;
  flowStatusName?: any;
  message: string;
  ext: null | string;
  createBy?: any;
  formCustom: string;
  formPath: string;
  flowCode?: any;
  version?: any;
  runDuration: string;
  nickName?: any;
}

export interface FlowInfoResponse {
  instanceId: string;
  list: Flow[];
}

/** 实例列表「表单」筛选选项（值为 flow_form.id 字符串） */
export interface FlowFormOption {
  formPath: string;
  formName?: string;
}

export interface FlowInstanceVariableResp {
  /**
   * json字符串 流程变量
   */
  variable: string;
  variableList: {
    key: string;
    value: any;
  }[];
}
