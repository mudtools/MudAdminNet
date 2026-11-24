export interface ButtonWithPermission {
  code: string;
  value: null | string;
  show: boolean;
}

export interface TaskInfo {
  id: string;
  categoryName: string;
  createTime: string;
  updateTime: string;
  delFlag?: any;
  definitionId: string;
  instanceId: string;
  flowName: string;
  businessId: string;
  nodeCode: string;
  nodeName: string;
  /**
   * >5.5.0版本才有自定义标题
   */
  businessTitle?: string;
  nodeType: number;
  permissionList?: any;
  userList?: any;
  formCustom: string;
  formPath: string;
  flowCode: string;
  version: string;
  flowStatus: string;
  flowStatusName: string;
  assigneeIds: string;
  assigneeNames: string;
  processedBy: string;
  type: string;
  nodeRatio?: string;
  createBy: string;
  createByName: string;
  targetNodeName?: string;
  buttonList: ButtonWithPermission[];
  /**
   * 当前待办任务 id 集合（仅 `/workflow/instance/pageByCurrent`（我发起的）返回；
   * 后端 FlowInstanceVo 的增量字段，催办按此投递站内信）。其余列表接口为 undefined。
   */
  currentTaskIds?: string[];
  /**
   * 是否可认领：节点兜底为候选池且当前无办理人（流程监控「全部待办」据此显示认领按钮）
   */
  claimable?: boolean;
  /**
   * 抄送是否未读（仅「我的抄送」列表返回；查看详情后由前端调用 ccRead 标记）
   */
  ccUnread?: boolean;
}

export interface CompleteTaskReqData {
  messageType: string[];
  flowCopyList: { userId: string; userName: string }[];
  taskId: ID;
  taskVariables: Record<string, any>;
  variables: any;
  // 附件ID 1,2,3,4形式
  fileId?: string;
  // 选人 key为节点code value为用户ID join(,)
  assigneeMap: { [key: string]: string };
}

/** 批量审批入参：逐条通过，失败项不影响成功项 */
export interface BatchApproveReqData {
  taskIds: ID[];
  message?: string;
}

/** 批量审批结果：成功条数 + 失败明细 */
export interface BatchApproveResult {
  successCount: number;
  failures: {
    nodeName?: string;
    reason: string;
    taskId: string;
  }[];
}

export interface StartWorkFlowReqData {
  /**
   * 业务ID
   */
  businessId: ID;
  /**
   * flowCode
   */
  flowCode: string;
  /**
   * 流程变量
   */
  variables: Record<string, any>;
  /**
   * 流程实例业务扩展业务对象 必须要有不能为null 可以为空对象
   */
  flowInstanceBizExtBo: Record<string, any>;
}

export interface TaskOperationData {
  message?: string;
  taskId: ID;
  // 单个操作人
  userId?: ID;
  // 多个操作人
  userIds?: IDS;
}

/**
 * 操作类型，委派 delegateTask、转办 transferTask、加签 addSignature、减签 reductionSignature
 */
export type TaskOperationType =
  'addSignature' | 'delegateTask' | 'reductionSignature' | 'transferTask';

export interface NextNodeInfo {
  skipList: string[];
  id: string;
  createTime: string;
  updateTime: string;
  delFlag: string;
  nodeType: number;
  definitionId: string;
  nodeCode: string;
  nodeName: string;
  permissionFlag: string;
  nodeRatio: string;
  coordinate: string;
  version: string;
  anyNodeSkip: any;
  listenerType: any;
  listenerPath: any;
  handlerType: any;
  handlerPath: any;
  formCustom: string;
  formPath: any;
  ext: string;
}
