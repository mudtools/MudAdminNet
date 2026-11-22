import type { ID, IDS, PageQuery, PageResult } from '@/api/common';

import type {
  FlowFormBo,
  FlowFormFieldVo,
  FlowFormQueryBo,
  FlowFormVo,
  FlowStartVo,
  OnlineFormStartBo,
  StartableDefinitionVo,
} from './model';

import { alovaInstance } from '@/utils/http';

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
