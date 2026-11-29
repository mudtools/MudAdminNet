import type { ID, IDS, PageQuery, PageResult } from '@/api/common';

import type {
  FlowFormAiSchemaVo,
  FlowFormBo,
  FlowFormCategoryBo,
  FlowFormCategoryTreeVo,
  FlowFormDesignVo,
  FlowFormFieldVo,
  FlowFormQueryBo,
  FlowFormReferencesVo,
  FlowFormVersionVo,
  FlowFormVo,
  FlowStartVo,
  OnlineFormStartBo,
  RemoteOptionItem,
  RemoteOptionSourceInfo,
  StartableDefinitionVo,
} from './model';

import { runtime } from '@/runtime';
import { ContentTypeEnum } from '@mud/contracts/http';

/** 在线表单附件上传结果（与 sys_oss 上传响应一致） */
export interface FlowFormUploadResult {
  fileName?: string;
  ossId?: string;
  url?: string;
}

/**
 * 在线表单附件上传（仅要求登录，附件落 sys_oss，提交时后端校验归属）
 * @param file 附件文件
 */
export function flowFormUpload(file: Blob | File) {
  return runtime.http.post<FlowFormUploadResult>(
    '/workflow/form/upload',
    { file },
    {
      timeout: 60_000,
      headers: {
        'Content-Type': ContentTypeEnum.FORM_DATA,
      },
    },
  );
}

/**
 * 表单库分页
 * @param params 查询条件 + 分页/排序
 */
export function flowFormList(params: FlowFormQueryBo & PageQuery) {
  return runtime.http.get<PageResult<FlowFormVo>>('/workflow/form/list', {
    params,
  });
}

/**
 * 表单详情（含 rule 内容）
 * @param id 表单主键
 */
export function flowFormInfo(id: ID) {
  return runtime.http.get<FlowFormVo>(`/workflow/form/${id}`);
}

/**
 * 表单字段元数据（字段权限下拉来源）
 * @param id 表单主键
 */
export function flowFormFields(id: ID, versionId?: ID) {
  return runtime.http.get<FlowFormFieldVo[]>(`/workflow/form/${id}/fields`, {
    params: versionId === undefined ? undefined : { versionId },
  });
}

/** 读取精确表单版本，不读取或改写工作草稿。 */
export function flowFormVersion(id: ID, versionId: ID) {
  return runtime.http.get<FlowFormDesignVo>(
    `/workflow/form/${id}/version/${versionId}`,
  );
}

/**
 * 表单引用清单（失效/删除前展示，与后端 Has* 同口径）
 * @param id 表单主键
 */
export function flowFormReferences(id: ID) {
  return runtime.http.get<FlowFormReferencesVo>(
    `/workflow/form/${id}/references`,
  );
}

/**
 * 表单版本历史（同编码全部版本，按更新时间倒序）
 * @param id 表单主键
 */
export function flowFormVersions(id: ID) {
  return runtime.http.get<FlowFormVersionVo[]>(`/workflow/form/${id}/versions`);
}

/**
 * 已发布表单（设计器/选择场景）
 */
export function flowFormPublished() {
  return runtime.http.get<FlowFormVo[]>('/workflow/form/published');
}

/**
 * 已登记的远程数据源（设计器只显示 sourceKey）
 */
export function flowFormOptionSources() {
  return runtime.http.get<RemoteOptionSourceInfo[]>('/workflow/form/options');
}

/**
 * 读取远程数据源选项（仅按后台登记的 sourceKey 出网）
 * @param sourceKey 后台登记的远程数据源键
 */
export function flowFormOptions(sourceKey: string) {
  return runtime.http.get<RemoteOptionItem[]>(
    `/workflow/form/options/${encodeURIComponent(sourceKey)}`,
  );
}

/**
 * 可发起的在线表单流程
 */
export function flowFormStartable() {
  return runtime.http.get<StartableDefinitionVo[]>('/workflow/form/startable');
}

/** 按已发布流程定义读取当前发布版表单，不使用表单库草稿 */
export function flowFormStartableInfo(definitionId: ID) {
  return runtime.http.get<FlowFormVo>(
    `/workflow/form/startable/${encodeURIComponent(String(definitionId))}`,
  );
}

/**
 * 新增表单草稿
 * @param data 表单基础信息
 */
export function flowFormAdd(data: FlowFormBo) {
  return runtime.http.postWithMsg<string>('/workflow/form', data);
}

/**
 * 修改表单基础信息（仅草稿）
 * @param data 表单基础信息
 */
export function flowFormUpdate(data: FlowFormBo) {
  return runtime.http.putWithMsg<void>('/workflow/form', data);
}

/**
 * 保存表单内容（仅草稿）
 * @param id 表单主键
 * @param formContent 包装后的 rule JSON
 */
export function flowFormSaveContent(id: ID, formContent: string) {
  return runtime.http.putWithMsg<void>(`/workflow/form/${id}/content`, {
    formContent,
  });
}

/**
 * 批量删除表单草稿
 * @param ids 表单主键集合
 */
export function flowFormRemove(ids: IDS) {
  return runtime.http.deleteWithMsg<void>(`/workflow/form/${ids}`);
}

/**
 * 发布表单
 * @param id 表单主键
 */
export function flowFormPublish(id: ID) {
  return runtime.http.putWithMsg<void>(`/workflow/form/publish/${id}`);
}

/**
 * 失效表单（被流程引用时后端拒绝）
 * @param id 表单主键
 */
export function flowFormInvalid(id: ID) {
  return runtime.http.putWithMsg<void>(`/workflow/form/invalid/${id}`);
}

/**
 * 复制为新版本草稿
 * @param id 表单主键
 */
export function flowFormCopy(id: ID) {
  return runtime.http.postWithMsg<string>(`/workflow/form/copy/${id}`);
}

/**
 * 表单结构 AI 生成（自然语言描述 → 包装后的 rule JSON；结果仍需前端确认后保存）
 * @param formId 表单主键（后端据此取当前版本作为增量基线，可空）
 * @param data 需求描述与可选已有结构
 */
export function flowFormAiSchema(
  formId: ID | undefined,
  data: { existingSchema?: string; prompt: string },
) {
  const url = formId
    ? `/workflow/form/ai/schema?formId=${encodeURIComponent(formId)}`
    : '/workflow/form/ai/schema';
  return runtime.http.post<FlowFormAiSchemaVo>(url, data, {
    timeout: 120_000,
  });
}

/**
 * 在线表单发起
 * @param data 流程定义 + 表单数据
 */
export function flowFormStart(data: OnlineFormStartBo) {
  return runtime.http.postWithMsg<FlowStartVo>('/workflow/form/start', data);
}

/**
 * 表单分类树（列表左侧树/设计器下拉/发起页分组）
 */
export function flowFormCategoryTree() {
  return runtime.http.get<FlowFormCategoryTreeVo[]>(
    '/workflow/form/category/tree',
  );
}

/**
 * 新增表单分类
 * @param data 分类信息（parentId 为 0 表示顶级）
 */
export function flowFormCategoryAdd(data: FlowFormCategoryBo) {
  return runtime.http.postWithMsg<void>('/workflow/form/category', data);
}

/**
 * 修改表单分类
 * @param data 分类信息（categoryId 必填，顶级分类不可改父级）
 */
export function flowFormCategoryUpdate(data: FlowFormCategoryBo) {
  return runtime.http.putWithMsg<void>('/workflow/form/category', data);
}

/**
 * 删除表单分类（存在下级或表单时后端拒绝）
 * @param id 分类主键
 */
export function flowFormCategoryRemove(id: ID) {
  return runtime.http.deleteWithMsg<void>(`/workflow/form/category/${id}`);
}
