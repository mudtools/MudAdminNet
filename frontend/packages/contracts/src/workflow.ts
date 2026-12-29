/** 工作流设计器与运行态预览共享契约。 */

import type { ID } from './common.js';

/** 流程表单的唯一结构化绑定；NONE 的持久化值为 null。 */
export type WorkflowFormBinding =
  | {
      formId: string;
      formVersionId: string;
      kind: 'ONLINE';
      route?: never;
    }
  | { formId?: never; formVersionId?: never; kind: 'BUSINESS'; route: string }
  | { formId?: never; formVersionId?: never; kind: 'NONE'; route?: never };

export type WorkflowFormBindingKind = WorkflowFormBinding['kind'];

export interface WorkflowFieldOption {
  disabled?: boolean;
  label: string;
  value: boolean | number | string;
}

export type WorkflowFieldOptionSource =
  | { dictType: string; kind: 'dict' }
  | { kind: 'remote'; sourceKey: string }
  | { kind: 'static' };

export type WorkflowValueType =
  | 'array'
  | 'boolean'
  | 'date'
  | 'datetime'
  | 'dept'
  | 'number'
  | 'object'
  | 'string'
  | 'user';

export type WorkflowValueShape =
  'multiSelect' | 'object' | 'range' | 'scalar' | 'singleSelect';

export type WorkflowConditionOperator =
  | 'between'
  | 'eq'
  | 'ge'
  | 'gt'
  | 'in'
  | 'le'
  | 'like'
  | 'lt'
  | 'ne'
  | 'notBetween'
  | 'notIn'
  | 'notLike';

/** 业务宿主登记并随定义发布固化的字段描述。 */
export interface WorkflowBusinessFormFieldDescriptor {
  allowedOperators: WorkflowConditionOperator[];
  conditionable: boolean;
  controlType: string;
  field: string;
  multiple?: boolean;
  optionSource?: WorkflowFieldOptionSource;
  options?: WorkflowFieldOption[];
  path: string;
  permissionable: boolean;
  serverOwned: boolean;
  title: string;
  unsupportedReason?: string;
  valueShape: WorkflowValueShape;
  valueType: WorkflowValueType;
}

/**
 * 存储态快照（含 route，由后端按绑定路由注入）；
 * 兼容旧数据读取，设计器不再产生该形态的编辑输入。
 */
export interface WorkflowBusinessFormDescriptor {
  schemaVersion: 1;
  engine: 'business-descriptor';
  route: string;
  fields: WorkflowBusinessFormFieldDescriptor[];
}

/** 编辑态输入（无 route）：route 的唯一真源是 formBinding。 */
export interface WorkflowBusinessFormDescriptorInput {
  schemaVersion: 1;
  engine: 'business-descriptor';
  fields: WorkflowBusinessFormFieldDescriptor[];
}

/** 在线表单精确版本的设计载荷；Schema 兼容原始 JSON 字符串与已解析对象。 */
export interface WorkflowFormDesign {
  formId: string;
  formVersionId: string;
  version: number;
  status: number;
  schema?: null | Record<string, unknown> | string;
  formContentHash?: string;
  formCode?: string;
  formName?: string;
  categoryId?: string;
}

/** 发起上下文：与详情返回的表单内容同源；提交时用作 expectedRevision。 */
export interface StartableFormContext {
  designRevision: string;
  formVersionId: string;
  fieldPermissions?: null | Record<string, string> | string;
}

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
  /** 仅「可发起流程详情」返回；表单库接口为 null。 */
  startContext?: null | StartableFormContext;
}

export interface TreeVo {
  id?: string;
  name?: string;
  parentId?: string;
  children: TreeVo[];
}

export interface DefJson {
  id?: ID | null;
  flowCode?: string;
  flowName?: string;
  modelValue?: string;
  category?: string;
  /** 发起页展示元数据：受控图标键 / #RRGGBB / 说明（≤500）。 */
  icon?: null | string;
  color?: null | string;
  description?: null | string;
  version?: string;
  isPublish?: number;
  /** 定义级默认绑定；null 或因全局忽略 null 而缺失的属性都表示无表单。 */
  formBinding?: null | WorkflowFormBinding;
  /** 单调设计 revision，雪花 ID 规则同样按字符串传输。 */
  designRevision?: string;
  /** 服务端定义状态（草稿/发布/失效），不使用 isPublish 推断可编辑性。 */
  definitionStatus?: string;
  canEdit?: boolean;
  /** 在线表单精确版本设计载荷；业务描述符快照仍位于开始节点 ext。 */
  formDesign?: WorkflowFormDesign;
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

export interface DesignerSaveFormBo {
  mode: 'business' | 'none' | 'online';
  formId?: string;
  formVersionId?: string;
  schema?: null | Record<string, unknown> | string;
  route?: string;
  /** 编辑态字段描述符；落库时由后端注入绑定 route 形成存储态快照。 */
  descriptor?: WorkflowBusinessFormDescriptorInput;
  expectedFormContentHash?: string;
  formCode?: string;
  formName?: string;
  categoryId?: string;
}

export interface DesignerSaveBo {
  expectedRevision: string;
  definition: DefJson;
  form: DesignerSaveFormBo;
}

export interface DesignerSaveVo {
  definitionId: string;
  /** 落库后的设计 revision：新增为 "0"，更新为 expectedRevision + 1；下次保存/发布必须回传该值。 */
  revision: string;
  formBinding: null | WorkflowFormBinding;
  formVersionId?: string;
  formContentHash?: string;
  savedAt: string;
}

export interface PublishFlowDefinitionBo {
  expectedRevision: string;
  expectedFormContentHash?: string;
}

export interface DesignerValidationIssue {
  branchId?: null | string;
  field?: null | string;
  level: string;
  message: string;
  stepId?: null | string;
  /** 发布阻断级提示（如缺默认分支）：预检通过也不得发布 */
  blocking?: boolean;
}

export interface DesignerValidationVo {
  issues: DesignerValidationIssue[];
  valid: boolean;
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
  /** 节点绑定；未配置（undefined）表示跟随定义级默认绑定。 */
  formBinding?: null | WorkflowFormBinding;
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
