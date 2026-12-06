import type { ID } from '@/api/common';
import type { FlowDefinitionSaveBo } from '@/api/workflow/definition/model';

/**
 * 流程定义弹窗表单态（只含可写字段；只读投影不进入表单）
 */
export interface ProcessDefinitionForm {
  category?: string;
  flowCode?: string;
  flowName?: string;
  id?: ID;
}

/**
 * 组装新增/修改共用的写模型：只保留后端 FlowDefinitionBo 接受的可写字段并 trim。
 * expectedRevision 由调用方在修改分支合并，避免纯函数依赖弹窗状态。
 * @param form 弹窗表单态
 * @returns 写模型
 */
export function toSavePayload(
  form: ProcessDefinitionForm,
): FlowDefinitionSaveBo {
  const payload: FlowDefinitionSaveBo = {
    category: form.category,
    flowCode: form.flowCode?.trim(),
    flowName: form.flowName?.trim(),
  };
  if (form.id !== undefined) {
    payload.id = form.id;
  }
  return payload;
}
