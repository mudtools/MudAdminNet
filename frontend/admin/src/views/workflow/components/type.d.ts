/**
 * myself 我发起的
 * readonly 只读 只用于查看
 * approve 审批(我的待办)
 * admin 流程监控 - 待办任务使用
 * finish 我的已办（仅提供「撤回(拿回)」这类基于历史任务的操作）
 */
export type ApprovalType =
  'admin' | 'approve' | 'finish' | 'myself' | 'readonly';

/**
 * 在线表单句柄：由审批面板创建，ApprovalDetails 把真实渲染器方法挂上来，
 * FlowActions/ApprovalModal 提交时通过同一句柄校验并取数，避免跨组件 ref 透传。
 */
export interface OnlineFormHandle {
  getData: () => Record<string, any>;
  validate: () => Promise<boolean>;
  /** 提交前等待当前表单附件上传结束，失败由控件提示并参与后续校验 */
  waitForUploads?: () => Promise<void>;
  /** 渲染器挂载后回填方法 */
  bind?: (
    renderer: null | {
      getData: () => Record<string, any>;
      validate: () => Promise<boolean>;
      waitForUploads: () => Promise<void>;
    },
  ) => void;
}
