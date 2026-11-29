/**
 * 审批人规则常量与快捷入口定义。
 *
 * 存储值必须与后端 WorkflowAssigneeService 解析口径保持一致：
 * - 发起人自己：`${initiator}`
 * - 直属上级：`manager`（未配置直属上级时回退部门负责人）
 * - 部门负责人：`deptLeader`
 * - 逐级审批：`level:dept:起..止|*` / `level:manager:起..止|*`
 * - 表单人员/部门字段：`formUser:formData.{path}` / `formDept:formData.{path}`
 * - 发起人部门负责人（SpEL 兼容写法）
 * - 角色/部门/岗位：`role:{id}` / `dept:{id}` / `post:{id}`
 */
export const INITIATOR_FLAG = '${initiator}';

export const DEPT_LEADER_FLAG =
  '#{@spelRuleComponent.selectDeptLeaderById(#initiatorDeptId)}';

/** 表单人员/部门字段办理人标识（path 可带或不带 formData. 前缀） */
export function formFieldRuleFlag(type: 'dept' | 'user', path: string): string {
  const normalized = path.startsWith('formData.')
    ? path
    : `formData.${path.trim()}`;
  return `${type === 'user' ? 'formUser' : 'formDept'}:${normalized}`;
}

/**
 * 是否为「节点面板直接写入、人员选择弹窗无法选到」的规则标识。
 *
 * 这些标识只能由 {@link PERSON_RULES} 快捷入口或逐级审批弹窗生成，人员弹窗的
 * handler-result 任何页签都不会返回它们。人员弹窗必须把它们与本页可选的人员/角色/
 * 部门/岗位区分开：只读展示，且不能被“清空”误删。
 */
export function isNodeRuleFlag(flag?: string): boolean {
  if (!flag) return false;
  return (
    flag === INITIATOR_FLAG ||
    flag === '$initiator' ||
    flag === DEPT_LEADER_FLAG ||
    flag === 'manager' ||
    flag === 'deptLeader' ||
    flag.startsWith('level:dept:') ||
    flag.startsWith('level:manager:') ||
    flag.startsWith('formUser:') ||
    flag.startsWith('formDept:')
  );
}

export type PersonRuleKind =
  | 'dept'
  | 'dept-leader'
  | 'form-dept'
  | 'form-user'
  | 'initiator'
  | 'level'
  | 'level-manager'
  | 'manager'
  | 'post'
  | 'role'
  | 'spel'
  | 'user';

export interface PersonRule {
  /** 规则标识 */
  kind: PersonRuleKind;
  /** 业务文案 */
  label: string;
  /** 打开人员弹窗时的页签（与后端 handler-type 一致） */
  tab?: string;
  /** 一键写入的存储值；为空表示需要打开人员弹窗 */
  flag?: string;
  /** 需要配置层级范围时由面板弹窗生成标识 */
  needsLevel?: boolean;
  /** 需要选择表单字段时，可选的字段值类型 */
  needsField?: 'dept' | 'user';
  /** 悬停说明 */
  hint: string;
}

/** 面板内审批人快捷规则（顺序即展示顺序） */
export const PERSON_RULES: PersonRule[] = [
  {
    kind: 'user',
    label: '指定成员',
    tab: '用户',
    hint: '指定到具体人员，仅被选中的人可以办理',
  },
  {
    kind: 'initiator',
    label: '发起人自己',
    flag: INITIATOR_FLAG,
    hint: '由流程发起人办理',
  },
  {
    kind: 'role',
    label: '角色',
    tab: '角色',
    hint: '该角色内的成员均可办理',
  },
  {
    kind: 'dept',
    label: '部门',
    tab: '部门',
    hint: '由引擎按部门解析实际办理人',
  },
  {
    kind: 'post',
    label: '岗位',
    tab: '岗位',
    hint: '该岗位上的人员均可办理',
  },
  {
    kind: 'manager',
    label: '直属上级',
    flag: 'manager',
    hint: '按用户汇报线取直属上级；未配置时回退所属部门负责人',
  },
  {
    kind: 'dept-leader',
    label: '部门负责人',
    flag: 'deptLeader',
    hint: '运行时按发起人所属部门解析负责人',
  },
  {
    kind: 'level',
    label: '逐级审批',
    needsLevel: true,
    hint: '按部门层级或汇报线逐级向上，可限定起止层级',
  },
  {
    kind: 'form-user',
    label: '表单人员',
    needsField: 'user',
    hint: '按表单中的人员选择字段动态指定办理人，支持多选',
  },
  {
    kind: 'form-dept',
    label: '表单部门',
    needsField: 'dept',
    hint: '按表单中的部门选择字段动态指定办理人，字段多选时展开全部成员',
  },
  {
    kind: 'spel',
    label: 'SpEL 表达式',
    tab: 'SpEL表达式',
    hint: '高级用法，按表达式在运行期计算办理人',
  },
];
