/**
 * 表单库契约：与后端 MudAdmin.Modules.Workflow/Dtos/FlowFormDtos.cs 1:1（camelCase）。
 * rule JSON 统一包装为 {schemaVersion, engine, engineVersion, rule, option}，由 rule-schema.ts 解析。
 */

/** 流程表单（表单库/设计器/运行时共用） */
export interface FlowFormVo {
  id: number;
  formCode?: string;
  formName?: string;
  version?: string;
  /** 0未发布 1已发布 9已失效 */
  isPublish: number;
  /** 0内置表单 1外挂表单 */
  formType: number;
  formPath?: null | string;
  formContent?: null | string;
  ext?: null | string;
  createTime?: null | string;
  updateTime?: null | string;
  /** 被多少个活流程定义引用（定义级或节点级绑定） */
  referenceCount?: number;
  /** 所属表单分类（可空，空为未分类） */
  categoryId?: null | number;
}

/** 表单版本历史行（同编码全部版本） */
export interface FlowFormVersionVo {
  id: number;
  version?: null | string;
  formName?: null | string;
  /** 0未发布 1已发布 9已失效 */
  isPublish: number;
  /** 该版本被多少个活流程定义引用 */
  referenceCount?: number;
  updateTime?: null | string;
}

/** 表单引用清单 */
export interface FlowFormReferencesVo {
  hasPublishedReference: boolean;
  hasInstanceReference: boolean;
  instanceCount: number;
  definitions: FlowFormReferenceDefinitionVo[];
}

export interface FlowFormReferenceDefinitionVo {
  definitionId: number;
  flowCode?: null | string;
  flowName?: null | string;
  version?: null | string;
  isPublish: number;
  nodeCodes: string[];
}

/** 表单新增/修改入参 */
export interface FlowFormBo {
  id?: null | number;
  formCode?: string;
  formName?: string;
  version?: null | string;
  formType?: number;
  formPath?: null | string;
  ext?: null | string;
  categoryId?: null | number;
}

/** 表单分页查询条件 */
export interface FlowFormQueryBo {
  formName?: string;
  formCode?: string;
  formType?: number;
  isPublish?: number;
  /** 表单分类（含后代分类） */
  categoryId?: number;
}

/** 表单分类树节点（左侧树/下拉分组共用） */
export interface FlowFormCategoryTreeVo {
  id: number;
  parentId: number;
  label: string;
  weight: number;
  children?: FlowFormCategoryTreeVo[];
}

/** 表单分类新增/修改入参 */
export interface FlowFormCategoryBo {
  categoryId?: null | number;
  parentId?: null | number;
  categoryName?: string;
  orderNum?: null | number;
}

/** 表单字段元数据 */
export interface FlowFormFieldVo {
  field?: string;
  title?: string;
  type?: string;
  path?: string;
  /** 服务端托管字段（单据编号）：值由发起/办理流程生成，客户端不可编辑 */
  serverOwned?: boolean;
}

/** 版本升级影响面：引用定义的处理方式 */
export type FlowFormUpgradeStrategy = 'copy' | 'inplace';

/** 版本升级目标版本（同编码已发布表单） */
export interface FlowFormUpgradeTargetVo {
  id: number;
  version?: null | string;
  formName?: null | string;
  updateTime?: null | string;
}

/** 版本升级影响面中的单个引用定义 */
export interface FlowFormUpgradeDefinitionVo {
  definitionId: number;
  flowCode?: null | string;
  flowName?: null | string;
  version?: null | string;
  isPublish: number;
  instanceCount: number;
  /** 绑定节点编码（空表示定义级绑定） */
  nodeCodes: string[];
  strategy: FlowFormUpgradeStrategy;
}

/** 版本升级影响面预览 */
export interface FlowFormUpgradePreviewVo {
  formId: number;
  formCode?: null | string;
  formName?: null | string;
  version?: null | string;
  isPublish: number;
  targets: FlowFormUpgradeTargetVo[];
  definitions: FlowFormUpgradeDefinitionVo[];
}

/** 版本升级执行入参 */
export interface FlowFormUpgradeApplyBo {
  targetFormId?: null | number;
}

/** 单个定义的升级结果（copy 时 definitionId 为新版本主键，草稿待发布） */
export interface FlowFormUpgradeResultVo {
  sourceDefinitionId: number;
  definitionId: number;
  flowCode?: null | string;
  flowName?: null | string;
  version?: null | string;
  mode: FlowFormUpgradeStrategy;
  instanceCount: number;
  isPublish: number;
}

/** 版本升级执行结果 */
export interface FlowFormUpgradeApplyVo {
  results: FlowFormUpgradeResultVo[];
}

/** 可发起的在线表单流程 */
export interface StartableDefinitionVo {
  definitionId: number;
  flowCode?: string;
  flowName?: string;
  category?: string;
  version?: string;
  formId: number;
  formName?: string;
  /** 申请节点字段权限（键为字段路径） */
  fieldPermissions?: null | Record<string, string>;
  /** 表单所属分类（发起页分组用，空为未分类） */
  formCategoryId?: null | number;
  formCategoryName?: null | string;
}

/** 在线表单发起入参 */
export interface OnlineFormStartBo {
  definitionId: number;
  businessTitle?: string;
  formData?: Record<string, any>;
  fileId?: string;
  flowCopyList?: { userId: string; userName?: string }[];
}

/** 发起结果 */
export interface FlowStartVo {
  processInstanceId: number;
  taskId?: null | number;
}

/** 分页结果（与后端 PageResult 对齐） */
export interface FormPageResult<T> {
  total: number;
  rows: T[];
}
