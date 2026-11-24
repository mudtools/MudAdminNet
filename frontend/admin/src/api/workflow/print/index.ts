import type { ID, IDS, PageQuery, PageResult } from '@/api/common';

import type {
  FlowPrintRenderBo,
  FlowPrintTemplate,
  FlowPrintTemplateBo,
  FlowPrintTemplateQueryBo,
  PrintTemplateEngine,
} from './model';

import { alovaInstance } from '@/utils/http';
import { EXPORT_TIMEOUT } from '@/utils/http/query';

/**
 * 打印模板分页（keyword 匹配名称；formId/formVersionId/enabled 精确）
 * @param params 查询条件 + 分页/排序
 */
export function flowPrintTemplateList(
  params?: FlowPrintTemplateQueryBo & PageQuery,
) {
  return alovaInstance.get<PageResult<FlowPrintTemplate>>(
    '/workflow/print-templates/list',
    { params },
  );
}

/**
 * 打印模板详情
 * @param id 模板主键
 */
export function flowPrintTemplateInfo(id: ID) {
  return alovaInstance.get<FlowPrintTemplate>(
    `/workflow/print-templates/${id}`,
  );
}

/**
 * 新增打印模板
 * @param data 模板信息
 */
export function flowPrintTemplateAdd(data: FlowPrintTemplateBo) {
  return alovaInstance.postWithMsg<ID>('/workflow/print-templates', data);
}

/**
 * 修改打印模板
 * @param data 模板信息（id 必填）
 */
export function flowPrintTemplateUpdate(data: FlowPrintTemplateBo) {
  return alovaInstance.putWithMsg<void>('/workflow/print-templates', data);
}

/**
 * 批量删除打印模板（逻辑删除）
 * @param ids 模板主键集合
 */
export function flowPrintTemplateRemove(ids: IDS) {
  return alovaInstance.deleteWithMsg<void>(`/workflow/print-templates/${ids}`);
}

/**
 * 模板引擎选项（上传页提示扩展名）
 */
export function flowPrintTemplateEngines() {
  return alovaInstance.get<PrintTemplateEngine[]>(
    '/workflow/print-templates/engines',
  );
}

/**
 * 按单据渲染模板（PDF 默认；DOCX 仅 WORD 引擎）
 * @param id 模板主键
 * @param data 单据 + 输出格式
 * @returns 文件二进制
 */
export function flowPrintTemplateRender(id: ID, data: FlowPrintRenderBo) {
  return alovaInstance.post<Blob>(
    `/workflow/print-templates/${id}/render`,
    data,
    {
      isTransformResponse: false,
      responseType: 'blob',
      timeout: EXPORT_TIMEOUT,
    },
  );
}
