import type { ID, IDS, PageQuery, PageResult } from '@/api/common';

import type {
  FlowFormBo,
  FlowFormCategoryBo,
  FlowFormCategoryTreeVo,
  FlowFormFieldVo,
  FlowFormQueryBo,
  FlowFormReferencesVo,
  FlowFormUpgradeApplyBo,
  FlowFormUpgradeApplyVo,
  FlowFormUpgradePreviewVo,
  FlowFormVersionVo,
  FlowFormVo,
  FlowStartVo,
  OnlineFormStartBo,
  StartableDefinitionVo,
} from './model';

import { alovaInstance } from '@/utils/http';
import { ContentTypeEnum } from '@/utils/http/helper';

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
  return alovaInstance.post<FlowFormUploadResult>(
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
  return alovaInstance.get<PageResult<FlowFormVo>>('/workflow/form/list', {
    params,
  });
}

/**
 * 表单详情（含 rule 内容）
 * @param id 表单主键
 */
export function flowFormInfo(id: ID) {
  return alovaInstance.get<FlowFormVo>(`/workflow/form/${id}`);
}

/**
 * 表单字段元数据（字段权限下拉来源）
 * @param id 表单主键
 */
export function flowFormFields(id: ID) {
  return alovaInstance.get<FlowFormFieldVo[]>(`/workflow/form/${id}/fields`);
}

/**
 * 表单引用清单（失效/删除前展示，与后端 Has* 同口径）
 * @param id 表单主键
 */
export function flowFormReferences(id: ID) {
  return alovaInstance.get<FlowFormReferencesVo>(
    `/workflow/form/${id}/references`,
  );
}

/**
 * 表单版本历史（同编码全部版本，按更新时间倒序）
 * @param id 表单主键
 */
export function flowFormVersions(id: ID) {
  return alovaInstance.get<FlowFormVersionVo[]>(
    `/workflow/form/${id}/versions`,
  );
}

/**
 * 版本升级影响面预览（引用定义 + 实例数 + 可选目标版本）
 * @param id 源表单主键
 */
export function flowFormUpgradePreview(id: ID) {
  return alovaInstance.post<FlowFormUpgradePreviewVo>(
    `/workflow/form/${id}/upgrade/preview`,
    {},
  );
}

/**
 * 版本升级执行（有实例复制定义新版本并改绑，不自动发布）
 * @param id 源表单主键
 * @param data 目标表单版本
 */
export function flowFormUpgradeApply(id: ID, data: FlowFormUpgradeApplyBo) {
  return alovaInstance.postWithMsg<FlowFormUpgradeApplyVo>(
    `/workflow/form/${id}/upgrade/apply`,
    data,
  );
}

/**
 * 已发布表单（设计器/选择场景）
 */
export function flowFormPublished() {
  return alovaInstance.get<FlowFormVo[]>('/workflow/form/published');
}

/**
 * 可发起的在线表单流程
 */
export function flowFormStartable() {
  return alovaInstance.get<StartableDefinitionVo[]>('/workflow/form/startable');
}

/**
 * 新增表单草稿
 * @param data 表单基础信息
 */
export function flowFormAdd(data: FlowFormBo) {
  return alovaInstance.postWithMsg<number>('/workflow/form', data);
}

/**
 * 修改表单基础信息（仅草稿）
 * @param data 表单基础信息
 */
export function flowFormUpdate(data: FlowFormBo) {
  return alovaInstance.putWithMsg<void>('/workflow/form', data);
}

/**
 * 保存表单内容（仅草稿）
 * @param id 表单主键
 * @param formContent 包装后的 rule JSON
 */
export function flowFormSaveContent(id: ID, formContent: string) {
  return alovaInstance.putWithMsg<void>(`/workflow/form/${id}/content`, {
    formContent,
  });
}

/**
 * 批量删除表单草稿
 * @param ids 表单主键集合
 */
export function flowFormRemove(ids: IDS) {
  return alovaInstance.deleteWithMsg<void>(`/workflow/form/${ids}`);
}

/**
 * 发布表单
 * @param id 表单主键
 */
export function flowFormPublish(id: ID) {
  return alovaInstance.putWithMsg<void>(`/workflow/form/publish/${id}`);
}

/**
 * 失效表单（被流程引用时后端拒绝）
 * @param id 表单主键
 */
export function flowFormInvalid(id: ID) {
  return alovaInstance.putWithMsg<void>(`/workflow/form/invalid/${id}`);
}

/**
 * 复制为新版本草稿
 * @param id 表单主键
 */
export function flowFormCopy(id: ID) {
  return alovaInstance.postWithMsg<number>(`/workflow/form/copy/${id}`);
}

/**
 * 在线表单发起
 * @param data 流程定义 + 表单数据
 */
export function flowFormStart(data: OnlineFormStartBo) {
  return alovaInstance.postWithMsg<FlowStartVo>('/workflow/form/start', data);
}

/**
 * 表单分类树（列表左侧树/设计器下拉/发起页分组）
 */
export function flowFormCategoryTree() {
  return alovaInstance.get<FlowFormCategoryTreeVo[]>(
    '/workflow/form/category/tree',
  );
}

/**
 * 新增表单分类
 * @param data 分类信息（parentId 为 0 表示顶级）
 */
export function flowFormCategoryAdd(data: FlowFormCategoryBo) {
  return alovaInstance.postWithMsg<void>('/workflow/form/category', data);
}

/**
 * 修改表单分类
 * @param data 分类信息（categoryId 必填，顶级分类不可改父级）
 */
export function flowFormCategoryUpdate(data: FlowFormCategoryBo) {
  return alovaInstance.putWithMsg<void>('/workflow/form/category', data);
}

/**
 * 删除表单分类（存在下级或表单时后端拒绝）
 * @param id 分类主键
 */
export function flowFormCategoryRemove(id: ID) {
  return alovaInstance.deleteWithMsg<void>(`/workflow/form/category/${id}`);
}
