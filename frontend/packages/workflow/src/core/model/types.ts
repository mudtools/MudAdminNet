/**
 * MIMIC（仿钉钉）设计器文档模型。
 *
 * 该模型是「结构化的顺序 + 分支树」，不包含画布坐标；
 * 序列化时才合成为后端 DefJson（start/between/gateway/end）。
 */
import type {
  WorkflowFormBinding,
  WorkflowFormDesign,
} from '@mud/contracts/workflow';

import type { NodeEventFields } from '../property-format.js';

/** 多人审批方式（sequence 为顺签：按配置顺序依次办理） */
export type CollaborativeWay = 'countersign' | 'or' | 'sequence' | 'vote';

/** 票签策略类型（expression 的 value 为完整表达式，如 `spel@@#{...}`） */
export type VoteType = 'expression' | 'passCount' | 'ratio' | 'rejectCount';

export interface VoteRule {
  type: VoteType;
  value: string;
}

/** 网关类型 */
export type GatewayKind = 'inclusive' | 'parallel' | 'serial';

/** 发起人（隐式节点，映射开始节点后的第一个 between） */
export interface FlowApplicant {
  id: string;
  name: string;
  permissionFlag?: string[];
  /** 发起人节点显式绑定；未配置时跟随定义级默认绑定。 */
  formBinding?: null | WorkflowFormBinding;
  listenerType?: string;
  listenerPath?: string;
  ext?: Record<string, unknown>;
  event?: NodeEventFields;
}

/** 节点业务种类（存放在节点 ext.NodeKindEnum；缺省为审批人） */
export type NodeKind =
  'approval' | 'automation' | 'cc' | 'recipient' | 'subProcess';

/** 自动化动作（node.ext.AutomationEnum 的 JSON 数组元素） */
export type AutomationAction =
  | {
      body?: string;
      /** 可选：引用连接器编码（配置了则忽略 method，由连接器决定） */
      connectorCode?: string;
      headers?: Record<string, string>;
      method: 'DELETE' | 'GET' | 'POST' | 'PUT';
      type: 'http';
      /** 连接器模式下为相对路径，留空使用基础地址；直连模式必须为 HTTP(S) 绝对地址 */
      url?: string;
    }
  | { content: string; type: 'message'; userIds: string }
  | { key: string; type: 'variable'; value: string };

/** 审批节点 */
export interface ApprovalStep {
  kind: 'approval';
  /** nodeCode */
  id: string;
  name: string;
  /** 节点业务种类；缺省视为审批人 */
  nodeKind?: NodeKind;
  /** 自动化动作（nodeKind=automation 时生效） */
  automation?: AutomationAction[];
  permissionFlag: string[];
  collaborativeWay: CollaborativeWay;
  vote?: VoteRule;
  /** 驳回目标（anyNodeSkip） */
  rejectTo?: string;
  /** 节点表单绑定；undefined 跟随定义级默认绑定，null 显式无表单。 */
  formBinding?: null | WorkflowFormBinding;
  listenerType?: string;
  listenerPath?: string;
  ext?: Record<string, unknown>;
  /**
   * 节点事件配置（定时/消息启动、定时/消息捕获、边界事件）。
   * 设计器只透传不编辑：一旦丢弃，已配置事件会在"打开保存一次"后永久丢失。
   */
  event?: NodeEventFields;
}

/** 分支节点（条件/并行/包含；decision 为规则集） */
export interface BranchStep {
  kind: 'branch';
  id: string;
  gateway: GatewayKind;
  branches: Branch[];
  /** 规则集：命中规则写变量后按规则目标路由，无命中走 else */
  decision?: boolean;
  /** 规则集节点名称（序列化为 nodeName） */
  name?: string;
  /** 仅用于往返稳定的网关开始/结束编码 */
  startCode?: string;
  endCode?: string;
}

/** 规则命中后的变量赋值 */
export interface DecisionAssignment {
  variable: string;
  expression: string;
}

/** 单条分支（规则集下即一条规则，else 的 condition 为空串） */
export interface Branch {
  id: string;
  name: string;
  /** eq@@leaveDays|3 / spel@@#leaveDays > 2；空串表示“其他情况”/else */
  condition?: string;
  /** 规则集命中后的赋值动作 */
  assignments?: DecisionAssignment[];
  steps: FlowStep[];
}

export type FlowStep = ApprovalStep | BranchStep;

/** 流程文档 */
export interface FlowDocument {
  id: null | string;
  flowCode: string;
  flowName: string;
  modelValue: 'MIMIC';
  category?: string;
  /** 发起页展示元数据：Iconify 图标名（如 mdi:file-word-outline）/ #RRGGBB / 说明（≤500）。 */
  icon?: null | string;
  color?: null | string;
  description?: null | string;
  /** 定义级默认绑定；NONE 存储为 null。 */
  formBinding: null | WorkflowFormBinding;
  /** 单调设计 revision，按字符串避免雪花 ID 精度丢失。 */
  designRevision: string;
  definitionStatus: string;
  canEdit: boolean;
  /** 在线表单精确版本载荷。 */
  formDesign?: WorkflowFormDesign;
  listenerType?: string;
  listenerPath?: string;
  /** 定义级扩展字段，原样透传 */
  ext?: string;
  /** 开始节点扩展字段（定时策略、默认变量等） */
  startExt?: Record<string, unknown>;
  /** 开始节点监听器与事件配置 */
  startListenerType?: string;
  startListenerPath?: string;
  startEvent?: NodeEventFields;
  version?: string;
  isPublish?: number;
  /** 隐式开始/结束节点编码（序列化用） */
  startCode: string;
  endCode: string;
  applicant: FlowApplicant;
  /** 不含发起人与结束，二者由 UI 隐式渲染 */
  steps: FlowStep[];
}

/** 选中对象 */
export type Selection =
  | { branchId: string; branchIndex: number; type: 'condition' }
  | { id: string; type: 'branch' }
  | { id: string; type: 'step' }
  | { type: 'applicant' }
  | { type: 'flow' };

/** 插入类型 */
export type InsertKind =
  | 'approval'
  | 'automation'
  | 'cc'
  | 'decision'
  | 'recipient'
  | 'subProcess'
  | GatewayKind;

/** 字段级表单权限 */
export type FieldPermissionMode =
  'editable' | 'hidden' | 'readonly' | 'required';

/** 字段权限编辑行 */
export interface FieldPermissionRow {
  field: string;
  mode: FieldPermissionMode;
}

/** 校验问题级别 */
export type FlowIssueLevel = 'error' | 'info' | 'warning';

/** 问题所在设计区（决定定位时切换到哪个 Tab） */
export type FlowIssueAnchor = 'basic' | 'flow' | 'form' | 'release';

/** 引导动作（由设计器消费，触发切换模式或跳转配置） */
export type FlowIssueAction =
  'goto-business-descriptor' | 'switch-no-form' | 'switch-online-form';

/** 校验问题 */
export interface FlowIssue {
  level: FlowIssueLevel;
  message: string;
  stepId?: string;
  branchId?: string;
  /** 字段级定位键（name/code/permissionFlag/condition 等） */
  field?: string;
  /** 所在设计区；缺省时按 stepId/branchId 推导定位层级 */
  anchor?: FlowIssueAnchor;
  /** 可选引导动作（保存拦截弹窗据此渲染出路按钮） */
  action?: FlowIssueAction;
  /** 仅 warning 有意义：blocking=true 时点击保存软拦截并弹引导，否则只展示不阻断 */
  blocking?: boolean;
}

let sequence = 0;

/** 生成短随机编码（新节点） */
export function newNodeCode(): string {
  sequence = (sequence + 1) % 1000;
  return `node_${Math.random().toString(36).slice(2, 7)}${sequence.toString(36)}`;
}

export function createApprovalStep(name = '审批人'): ApprovalStep {
  return {
    kind: 'approval',
    id: newNodeCode(),
    name,
    permissionFlag: [],
    collaborativeWay: 'or',
    // 新节点默认跟随流程定义级表单绑定
  };
}

const NODE_KIND_NAME: Record<NodeKind, string> = {
  approval: '审批人',
  automation: '自动化',
  cc: '抄送人',
  recipient: '办理人',
  subProcess: '子流程',
};

/** 按业务种类创建节点（cc/recipient/automation/subProcess 复用审批节点结构，靠 ext 区分） */
export function createNodeStep(kind: NodeKind): ApprovalStep {
  const step = createApprovalStep(NODE_KIND_NAME[kind]);
  if (kind !== 'approval') step.nodeKind = kind;
  if (kind === 'automation') step.automation = [];
  if (kind === 'subProcess') {
    step.ext = { SubProcessVersionPolicy: 'latest' };
  }
  return step;
}

export function createBranch(gateway: GatewayKind, index: number): Branch {
  return {
    id: `branch_${Math.random().toString(36).slice(2, 8)}`,
    name: `分支${index + 1}`,
    condition: gateway === 'parallel' ? undefined : '',
    steps: [],
  };
}

export function createBranchStep(gateway: GatewayKind): BranchStep {
  // 互斥网关默认一条待填条件 + 一条其他情况，避免初始就有两条无条件线
  const branches =
    gateway === 'serial'
      ? [
          { ...createBranch(gateway, 0), condition: 'eq@@|' },
          createBranch(gateway, 1),
        ]
      : [createBranch(gateway, 0), createBranch(gateway, 1)];
  return {
    kind: 'branch',
    id: newNodeCode(),
    gateway,
    branches,
  };
}

/** 规则集：默认一条待填条件规则 + 一条 else，规则顺序即匹配顺序 */
export function createDecisionBranchStep(): BranchStep {
  return {
    kind: 'branch',
    id: newNodeCode(),
    gateway: 'serial',
    decision: true,
    name: '规则集',
    branches: [
      { ...createBranch('serial', 0), name: '规则1', condition: 'eq@@|' },
      { ...createBranch('serial', 1), name: 'else', condition: '' },
    ],
  };
}

export function createEmptyDocument(): FlowDocument {
  return {
    id: null,
    flowCode: '',
    flowName: '',
    modelValue: 'MIMIC',
    formBinding: null,
    designRevision: '0',
    definitionStatus: 'draft',
    canEdit: true,
    startCode: 'start',
    endCode: 'end',
    applicant: {
      id: 'apply',
      name: '发起人',
      permissionFlag: ['${initiator}'],
    },
    steps: [],
  };
}

/** 深拷贝（模型仅含 JSON 值） */
export function cloneDocument(document: FlowDocument): FlowDocument {
  return JSON.parse(JSON.stringify(document)) as FlowDocument;
}
