/**
 * 表单库契约：与后端 RuoYi.Modules.Workflow/Dtos/FlowFormDtos.cs 1:1（camelCase）。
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
}

/** 表单分页查询条件 */
export interface FlowFormQueryBo {
  formName?: string;
  formCode?: string;
  formType?: number;
  isPublish?: number;
}

/** 表单字段元数据 */
export interface FlowFormFieldVo {
  field?: string;
  title?: string;
  type?: string;
  path?: string;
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
