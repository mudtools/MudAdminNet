/**
 * 表单数据契约：与后端 MudAdmin.Modules.Workflow/Dtos/FlowFormDataDtos.cs 1:1（camelCase）。
 * 单据投影（flow_form_data）：状态由流程实例派生，版本在发起时固化。
 */

/** 单据列表行 */
export interface FlowFormDataVo {
  id: string;
  formId: string;
  formCode?: null | string;
  formVersion?: null | string;
  definitionId: string;
  instanceId: string;
  /** 业务单号（{form_code}-{雪花}） */
  businessId: string;
  businessTitle?: null | string;
  /** 表单数据（当前全量 JSON，动态列取值来源） */
  data?: null | Record<string, any>;
  /** 流程状态（由实例派生） */
  status?: null | string;
  /** 当前节点名称 */
  nodeName?: null | string;
  createBy?: null | string;
  createByName?: null | string;
  createTime?: null | string;
}

/** 单据分页查询条件 */
export interface FlowFormDataQueryBo {
  /** 关键词：业务单号/单据标题模糊匹配 */
  keyword?: string;
  businessId?: string;
  businessTitle?: string;
  status?: string;
  /** 提交人 id 集合 */
  createByIds?: string[];
  beginTime?: string;
  endTime?: string;
}

/** 单据详情（含表单内容供只读渲染） */
export interface FlowFormDataDetailVo {
  id: string;
  formId: string;
  formCode?: null | string;
  formVersion?: null | string;
  definitionId: string;
  instanceId: string;
  businessId: string;
  businessTitle?: null | string;
  status?: null | string;
  nodeName?: null | string;
  createBy?: null | string;
  createByName?: null | string;
  createTime?: null | string;
  data?: null | Record<string, any>;
  /** 单据归属表单（含 formContent） */
  form?: null | {
    categoryId?: null | string;
    formCode?: null | string;
    formContent?: null | string;
    formName?: null | string;
    formType: number;
    id: string;
    isPublish: number;
    version?: null | string;
  };
}

/** 单据统计概览 */
export interface FlowFormDataStatisticsVo {
  total: number;
  statuses: FlowFormDataStatusCountVo[];
}

export interface FlowFormDataStatusCountVo {
  status: string;
  count: number;
}
