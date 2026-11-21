/**
 * myself 我发起的
 * readonly 只读 只用于查看
 * approve 审批(我的待办)
 * admin 流程监控 - 待办任务使用
 * finish 我的已办（仅提供「撤回(拿回)」这类基于历史任务的操作）
 */
export type ApprovalType = 'admin' | 'approve' | 'finish' | 'myself' | 'readonly';

/**
 * 在线表单句柄：由审批面板创建，ApprovalDetails 把真实渲染器方法挂上来，
 * FlowActions/ApprovalModal 提交时通过同一句柄校验并取数，避免跨组件 ref 透传。
 */
export interface OnlineFormHandle {
  validate: () => Promise<boolean>;
  getData: () => Record<string, any>;
  /** 渲染器挂载后回填方法 */
  bind?: (renderer: null | { validate: () => Promise<boolean>; getData: () => Record<string, any> }) => void;
}
