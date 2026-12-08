import type { I18n } from 'vue-i18n';

import type { WorkflowApiResolver } from '../core/api-resolver.js';
import type { StartWorkFlowReqData } from '../core/runtime-types.js';

export type {
  WorkflowApiResolver,
  WorkflowAttachment,
  WorkflowDirectoryApi,
  WorkflowFormRuntimeApi,
  WorkflowLeaveApi,
  WorkflowNextNodeQuery,
  WorkflowStartApi,
  WorkflowTaskApi,
} from '../core/api-resolver.js';

export interface WorkflowViewContext {
  api: WorkflowApiResolver;
  hasAccess: (codes: string[]) => boolean;
  /** 草稿、使用记录等浏览器存储的命名空间，避免管理端与业务端互相覆盖。 */
  namespace?: string;
  /**
   * 宿主 i18n 实例：表单运行期控件（通用选择器）依赖 vue-i18n，
   * 需注册进 form-create 创建的独立应用，否则 `useI18n` 抛未安装。
   */
  i18n?: I18n;
  /**
   * 任务列表跳转（宿主注入）：管理端未注册业务端路由，不注入；
   * 共享包因此不出现任何业务端路由字面量。
   */
  openTaskList?: (kind: WorkflowTaskListKind) => void;
}

export type WorkflowTaskListKind = 'copy' | 'finished' | 'started' | 'waiting';

/** 兼容发起流程请求的类型命名。 */
export type WorkflowStartRequest = StartWorkFlowReqData;
