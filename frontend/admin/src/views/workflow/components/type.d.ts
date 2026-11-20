/**
 * myself 我发起的
 * readonly 只读 只用于查看
 * approve 审批(我的待办)
 * admin 流程监控 - 待办任务使用
 * finish 我的已办（仅提供「撤回(拿回)」这类基于历史任务的操作）
 */
export type ApprovalType = 'admin' | 'approve' | 'finish' | 'myself' | 'readonly';
