import type { ID } from '@/api/common';
import type { WorkflowFormBinding } from '@mud/contracts/workflow';

export interface ProcessDefinition {
  id: string;
  createTime: string;
  updateTime: string;
  delFlag: string;
  flowCode: string;
  flowName: string;
  category: string;
  categoryName: string;
  version: string;
  isPublish: number;
  designRevision: string;
  definitionStatus: string;
  /** 定义级默认表单绑定；未绑定时后端因忽略 null 而不输出该键，只读展示用 */
  formBinding?: null | WorkflowFormBinding;
  activityStatus: number;
  listenerType?: any;
  listenerPath?: any;
  ext?: any;
}

/**
 * 新增/修改流程定义可写字段（对齐后端 FlowDefinitionBo）。
 * FormPath/FormBinding/Version/IsPublish 均为读视图投影，禁止回传。
 */
export interface FlowDefinitionSaveBo {
  category?: string;
  flowCode?: string;
  flowName?: string;
  id?: ID;
}

/** 修改流程定义：主键与并发修订号必填（flowCode 仅作身份回显，后端拒绝改写） */
export interface FlowDefinitionUpdateBo extends FlowDefinitionSaveBo {
  expectedRevision: string;
  id: ID;
}
