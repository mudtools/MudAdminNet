export const DictEnum = {
  BILL_RULE_CATEGORY: 'bill_rule_category', // 单据规则分类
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
  WF_PRINT_ENGINE: 'wf_print_engine', // 打印模板引擎
  WF_TASK_STATUS: 'wf_task_status', // 任务状态
  WF_TRIGGER_RECORD_STATUS: 'wf_trigger_record_status', // 触发器执行状态
  WF_TRIGGER_SOURCE: 'wf_trigger_source', // 触发器来源类型
} as const;

export type DictEnumKey = keyof typeof DictEnum;
