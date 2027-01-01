export const DictEnum = {
  BILL_RULE_CATEGORY: 'bill_rule_category', // 单据规则分类
  DOCUMENT_ACCESS_ACTION: 'document_access_action', // 文档访问动作
  DOCUMENT_STATUS: 'document_status', // 文档状态
  SYS_COMMON_STATUS: 'sys_common_status',
  SYS_DEVICE_TYPE: 'sys_device_type', // 设备类型
  SYS_GRANT_TYPE: 'sys_grant_type', // 授权类型
  SYS_NORMAL_DISABLE: 'sys_normal_disable',
  SYS_NOTICE_STATUS: 'sys_notice_status', // 通知状态
  SYS_NOTICE_TYPE: 'sys_notice_type', // 通知类型
  SYS_OPER_TYPE: 'sys_oper_type', // 操作类型
  SYS_OSS_ACCESS_POLICY: 'oss_access_policy', // oss权限桶类型
  SYS_SHOW_HIDE: 'sys_show_hide', // 显示状态
  SYS_USER_GENDER: 'sys_user_gender', // 性别
  SYS_YES_NO: 'sys_yes_no', // 是否
  WF_BUSINESS_STATUS: 'wf_business_status', // 业务状态
  WF_CONNECTOR_CREDENTIAL: 'wf_connector_credential', // 连接器凭据类型
  WF_FORM_TYPE: 'wf_form_type', // 表单类型
  WF_FORM_PUBLISH_STATUS: 'wf_form_publish_status', // 表单发布状态
  WF_PRINT_ENGINE: 'wf_print_engine', // 打印模板引擎
  WF_TASK_STATUS: 'wf_task_status', // 任务状态
  WF_TRIGGER_RECORD_STATUS: 'wf_trigger_record_status', // 触发器执行状态
  WF_TRIGGER_SOURCE: 'wf_trigger_source', // 触发器来源类型
  WF_EVENT_WAIT_STATUS: 'wf_event_wait_status', // 事件等待状态
  WF_EVENT_TYPE: 'wf_event_type', // 事件类型
  AI_KNOWLEDGE_DOC_STATUS: 'ai_knowledge_doc_status', // AI 知识库文档处理状态
  AI_KNOWLEDGE_VECTOR_SYNC_STATUS: 'ai_knowledge_vector_sync_status', // AI 知识库向量同步状态
  AI_KNOWLEDGE_OCR_MODE: 'ai_knowledge_ocr_mode', // AI 知识库解析档位
  AI_KNOWLEDGE_OCR_FAILURE_KIND: 'ai_knowledge_ocr_failure_kind', // AI 知识库 OCR 失败分类
  AI_AGENT_RUN_STATUS: 'ai_agent_run_status', // AI 自动运行状态
  AI_AGENT_RUN_IDENTITY: 'ai_agent_run_identity', // AI 自动运行身份模式
  AI_AGENT_RUN_DELIVERY: 'ai_agent_run_delivery', // AI 自动运行结果投递状态
  AI_WORKFLOW_RUN_STATUS: 'ai_workflow_run_status', // AI 编排运行状态
  AI_WORKFLOW_RUN_SOURCE: 'ai_workflow_run_source', // AI 编排运行来源
  AI_EVAL_RUN_STATUS: 'ai_eval_run_status', // AI 评测运行状态
  AI_AGENT_VERSION_STATUS: 'ai_agent_version_status', // AI 智能体版本状态
  AI_AGENT_CHAT_MODE: 'ai_agent_chat_mode', // AI 会话工作模式
  AI_REASONING_EFFORT: 'ai_reasoning_effort', // AI 推理档位
  AI_REASONING_OUTPUT: 'ai_reasoning_output', // AI 思考输出模式
  AI_QUOTA_SUBJECT_TYPE: 'ai_quota_subject_type', // AI 配额主体类型
  AI_QUOTA_CONFLICT_POLICY: 'ai_quota_conflict_policy', // AI 配额冲突策略
  AI_USAGE_DIMENSION: 'ai_usage_dimension', // AI 用量聚合维度
  AI_MEMORY_TYPE: 'ai_memory_type', // AI 记忆类型
  AI_MCP_TRANSPORT_TYPE: 'ai_mcp_transport_type', // AI MCP 服务传输类型
  SCHED_TRIGGER_TYPE: 'sched_trigger_type', // 调度触发类型
  SCHED_JOB_SYNC_STATE: 'sched_job_sync_state', // 自定义任务同步状态
  SCHED_INSTANCE_ROLE: 'sched_instance_role', // 调度实例角色
  SYS_BUSINESS_APP_STATUS: 'sys_business_app_status', // 业务应用状态
  MESSAGE_CATEGORY: 'message_category', // 站内消息分类
  WF_TASK_SCOPE: 'wf_task_scope', // 工作流任务范围（待办/抄送/已办）
  WF_ACTIVITY_STATUS: 'wf_activity_status', // 流程定义/实例激活状态（1=激活 0=挂起）
} as const;

export type DictEnumKey = keyof typeof DictEnum;

const DICT_ENUM_VALUES: ReadonlySet<string> = new Set(
  Object.values(DictEnum) as string[],
);

/**
 * 是否为前端已登记的业务枚举字典。
 *
 * 登记类型的取值是前后端协议真值，只允许改标签/颜色/排序/默认项，不允许增删或改写键值。
 * @param dictType 字典类型
 */
export function isRegisteredDictType(dictType: string): boolean {
  return DICT_ENUM_VALUES.has(dictType);
}
