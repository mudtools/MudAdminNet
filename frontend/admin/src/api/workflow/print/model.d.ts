/**
 * 打印模板契约：与后端 MudAdmin.Modules.Workflow/Dtos/FlowPrintTemplateDtos.cs 1:1（camelCase）。
 * 模板绑定表单表头 + 具体版本，占位符经字段映射从单据数据取值。
 */

/** 模板引擎（与后端 PrintTemplateEngine 对齐） */
export type PrintTemplateEngine = 'HTML' | 'WORD' | string;

/** 打印模板视图对象 */
export interface FlowPrintTemplate {
  /** 雪花 id 由后端序列化为字符串，避免 JS 精度丢失 */
  id: string;
  name: string;
  formId: string;
  formCode?: null | string;
  formName?: null | string;
  formVersionId: string;
  /** 表单版本号（展示为 vN） */
  formVersion: number;
  engine: PrintTemplateEngine;
  /** 模板文件（sys_oss.id） */
  templateOssId: string;
  /** 字段映射：占位符 → 数据路径 */
  fieldMapping: string;
  enabled: number;
  remark?: null | string;
  createTime?: null | string;
}

/** 打印模板新增/修改入参 */
export interface FlowPrintTemplateBo {
  id?: null | string;
  name?: string;
  formId?: null | string;
  formVersionId?: null | string;
  engine?: PrintTemplateEngine;
  templateOssId?: null | string;
  fieldMapping?: string;
  enabled?: number;
  remark?: null | string;
}

/** 打印模板分页查询条件 */
export interface FlowPrintTemplateQueryBo {
  keyword?: string;
  formId?: string;
  formVersionId?: string;
  enabled?: number;
}

/** 渲染入参：按单据输出 */
export interface FlowPrintRenderBo {
  /** 单据id（flow_form_data.id） */
  dataId?: string;
  /** 输出格式（PDF 默认；DOCX 仅 WORD 引擎） */
  outputFormat?: 'DOCX' | 'PDF';
}
