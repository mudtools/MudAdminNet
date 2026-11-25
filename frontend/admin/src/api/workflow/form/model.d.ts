/**
 * 表单库契约：与后端 MudAdmin.Modules.Workflow/Dtos/FlowFormDtos.cs 1:1（camelCase）。
 * rule JSON 统一包装为 {schemaVersion, engine, engineVersion, rule, option}，由 rule-schema.ts 解析。
 */

/** 流程表单（表单库/设计器/运行时共用） */
export interface FlowFormVo {
  id: string;
  formCode?: string;
  formName?: string;
  version?: string;
  /** 0未发布 1已发布 9已失效（表头生命周期状态） */
  isPublish: number;
  /** 是否存在未发布草稿版本（工作版本为草稿） */
  hasDraft?: boolean;
  /** 0内置表单 1业务表单 */
  formType: number;
  formPath?: null | string;
  formContent?: null | string;
  ext?: null | string;
  createTime?: null | string;
  updateTime?: null | string;
  /** 被多少个活流程定义引用（定义级或节点级绑定） */
  referenceCount?: number;
  /** 所属表单分类（可空，空为未分类） */
  categoryId?: null | string;
}

/** 表单版本历史行（同一表头全部版本） */
export interface FlowFormVersionVo {
  id: string;
  version?: null | string;
  formName?: null | string;
  /** 0未发布 1已发布 9已失效 */
  isPublish: number;
  /** 该版本被多少个活流程定义引用 */
  referenceCount?: number;
  /** 发布时间 */
  publishedAt?: null | string;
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
  definitionId: string;
  flowCode?: null | string;
  flowName?: null | string;
  version?: null | string;
  isPublish: number;
  nodeCodes: string[];
}

/** 表单新增/修改入参（版本号由服务端在表头内递增，新增固定从 v1 开始） */
export interface FlowFormBo {
  id?: null | string;
  formCode?: string;
  formName?: string;
  formType?: number;
  formPath?: null | string;
  ext?: null | string;
  categoryId?: null | string;
}

/** 远程数据源选项（服务端已按登记键出网并统一为字符串 label/value） */
export interface RemoteOptionItem {
  label: string;
  value: string;
}

/** 已登记的远程数据源（设计器只暴露 sourceKey，真实地址不出现在前端） */
export interface RemoteOptionSourceInfo {
  sourceKey: string;
}

/** 表单分页查询条件 */
export interface FlowFormQueryBo {
  formName?: string;
  formCode?: string;
  formType?: number;
  isPublish?: number;
  /** 表单分类（含后代分类） */
  categoryId?: string;
}

/** 表单分类树节点（左侧树/下拉分组共用） */
export interface FlowFormCategoryTreeVo {
  id: string;
  parentId: string;
  label: string;
  weight: number;
  children?: FlowFormCategoryTreeVo[];
}

/** 表单分类新增/修改入参 */
export interface FlowFormCategoryBo {
  categoryId?: null | string;
  parentId?: null | string;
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

/** 可发起的在线表单流程 */
export interface StartableDefinitionVo {
  definitionId: string;
  flowCode?: string;
  flowName?: string;
  category?: string;
  version?: string;
  formId: string;
  formName?: string;
  /** 申请节点字段权限（键为字段路径） */
  fieldPermissions?: null | Record<string, string>;
  /** 表单所属分类（发起页分组用，空为未分类） */
  formCategoryId?: null | string;
  formCategoryName?: null | string;
}

/** 在线表单发起入参 */
export interface OnlineFormStartBo {
  definitionId: string;
  businessTitle?: string;
  formData?: Record<string, any>;
  fileId?: string;
  flowCopyList?: { userId: string; userName?: string }[];
}

/** 表单结构 AI 生成结果（schema 为包装后的 rule JSON 文本，仍需二次校验） */
export interface FlowFormAiSchemaVo {
  success: boolean;
  schema?: null | string;
  message?: null | string;
  modelKey?: null | string;
}

/** 发起结果 */
export interface FlowStartVo {
  processInstanceId: string;
  taskId?: null | string;
}

/** 分页结果（与后端 PageResult 对齐） */
export interface FormPageResult<T> {
  total: number;
  rows: T[];
}
