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
  canEdit: boolean;
  formBinding: null | WorkflowFormBinding;
  activityStatus: number;
  listenerType?: any;
  listenerPath?: any;
  ext?: any;
}
