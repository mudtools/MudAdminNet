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
  /** 字段变更明细（与上一条带快照的留痕对比；首次留痕为空） */
  fieldChanges?: FlowFieldChange[];
}

/** 办理留痕字段变更（值已由后端格式化为展示文本，null 表示该侧为空） */
export interface FlowFieldChange {
  field: string;
  label: string;
  oldValue: null | string;
  newValue: null | string;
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

/** 实例版本迁移选项（当前待办节点 + 同编码已发布版本） */
export interface FlowMigrateInfo {
  definitionId: number;
  definitionVersion?: string;
  flowCode?: string;
  instanceId: number;
  nodes: FlowMigrateNode[];
  versions: FlowMigrateVersion[];
}

/** 迁移节点（编码 + 名称） */
export interface FlowMigrateNode {
  nodeCode: string;
  nodeName?: string;
}

/** 可迁移的目标版本及其审批/办理节点 */
export interface FlowMigrateVersion {
  definitionId: number;
  flowName?: string;
  nodes: FlowMigrateNode[];
  version?: string;
}

/** 实例版本迁移入参（nodeMapping：当前待办节点编码 → 目标版本节点编码） */
export interface FlowMigrateReqData {
  instanceId: number | string;
  message?: string;
  nodeMapping?: Record<string, string>;
  targetDefinitionId: number | string;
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
