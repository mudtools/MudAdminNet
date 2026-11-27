/** 工作流设计器与运行态预览共享契约。 */

export interface FlowFormVo {
  id: string;
  formCode?: string;
  formName?: string;
  version?: string;
  isPublish: number;
  hasDraft?: boolean;
  formType: number;
  formPath?: null | string;
  formContent?: null | string;
  ext?: null | string;
  createTime?: null | string;
  updateTime?: null | string;
  referenceCount?: number;
  categoryId?: null | string;
}

export interface TreeVo {
  id?: string;
  name?: string;
  parentId?: string;
  children: TreeVo[];
}

export interface DefJson {
  id?: null | number | string;
  flowCode?: string;
  flowName?: string;
  modelValue?: string;
  category?: string;
  version?: string;
  isPublish?: number;
  formCustom?: string;
  formPath?: string;
  listenerType?: string;
  listenerPath?: string;
  ext?: string;
  createBy?: string;
  updateBy?: string;
  nodeList: NodeJson[];
  instance?: unknown;
  chartStatusColor?: string[];
  topTextShow?: boolean;
  categoryList?: TreeVo[];
  formPathList?: TreeVo[];
  topText?: string;
}

export interface NodeJson {
  nodeType?: number;
  nodeCode?: string;
  nodeName?: string;
  permissionFlag?: string;
  nodeRatio?: string;
  coordinate?: string;
  anyNodeSkip?: string;
  listenerType?: string;
  listenerPath?: string;
  formCustom?: string;
  formPath?: string;
  ext?: string;
  eventType?: string;
  eventName?: string;
  attachedToNodeCode?: string;
  interrupting?: string;
  createBy?: string;
  updateBy?: string;
  skipList: SkipJson[];
  status?: number;
  promptContent?: PromptContentVo;
}

export interface PromptContentVo {
  info: PromptInfoItemVo[];
}

export interface PromptInfoItemVo {
  prefix?: string;
  content?: string;
}

export interface SkipJson {
  nowNodeCode?: string;
  nextNodeCode?: string;
  skipName?: string;
  skipType?: string;
  skipCondition?: string;
  coordinate?: string;
  createBy?: string;
  updateBy?: string;
}

export interface WorkflowItemBase {
  id: string;
  createTime?: null | string;
  updateTime?: null | string;
  definitionId: string;
  flowName?: null | string;
  businessId?: null | string;
  nodeCode?: null | string;
  nodeName?: null | string;
  nodeType: null | number;
  formCustom?: null | string;
  formPath?: null | string;
  flowCode?: null | string;
  version?: null | string;
  flowStatus?: null | string;
  flowStatusName?: null | string;
  category?: null | string;
  categoryName?: null | string;
  createBy?: null | string;
  createByName?: null | string;
  businessCode?: null | string;
  businessTitle?: null | string;
}

export interface FlowFieldChange {
  field: string;
  label: string;
  oldValue: null | string;
  newValue: null | string;
}

export interface FlowHisTaskInfo extends WorkflowItemBase {
  instanceId: string;
  taskId: string;
  cooperateType?: null | string;
  cooperateTypeName?: null | string;
  targetNodeCode?: null | string;
  targetNodeName?: null | string;
  approver?: null | string;
  approverName?: null | string;
  collaborator?: null | string;
  skipType?: null | string;
  flowTaskStatus?: null | string;
  message?: null | string;
  ext?: null | string;
  runDuration?: null | string;
  fieldChanges?: FlowFieldChange[] | null;
}
