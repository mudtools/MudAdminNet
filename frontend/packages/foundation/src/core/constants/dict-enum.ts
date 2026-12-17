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
