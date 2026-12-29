import type {
  ChildNodeVo,
  HandlerAuthVo,
  ListenerVo,
} from '@/api/workflow/designer/model';
import type {
  FieldPermissionRow,
  FlowIssue,
  ListenerRow,
  VoteType,
  WorkflowFieldDescriptor,
  WorkflowFormBinding,
} from '@mud/workflow/core';

import type { InjectionKey } from 'vue';

import type { FormMode } from './use-approval-step';

import { inject, reactive } from 'vue';

import { permissionFlagLabel } from '@mud/workflow/core';

/** 审批节点面板内部上下文（provide/inject，值已由壳 reactive 铺平） */
export interface ApprovalNodeContext {
  activeTab: string;
  addFlag: () => void;
  addRuleFlag: (flag: string) => void;
  allowSelf: boolean;
  businessRoute: string;
  changeFormMode: (value: unknown) => void;
  changeTimeoutAction: (value: unknown) => void;
  codeDraft: string;
  codeError: string;
  collaborativeWay: string;
  confirmLevel: () => void;
  defaultOnlineBinding: null | WorkflowFormBinding;
  disabled: boolean;
  errorCount: number;
  errors: FlowIssue[];
  ext: Record<string, any>;
  /** 高级页签注册的扩展属性自检回调（含校验态）。 */
  extValidator: { fn: (() => Promise<boolean>) | null };
  fieldDescriptors: readonly WorkflowFieldDescriptor[] | undefined;
  fieldPermissions: FieldPermissionRow[];
  flagInput: string;
  flags: string[];
  formBindingError: string;
  formMode: FormMode;
  formModeOptions: { disabled?: boolean; label: string; value: FormMode }[];
  handleApprovalType: (value: 'manual' | 'timeout') => void;
  handleCodeBlur: () => void;
  handleRemove: () => void;
  handleTimeoutBlur: () => void;
  handleUserSelect: (selected: HandlerAuthVo[]) => void;
  isTimeoutApproval: boolean;
  knownExtList: ChildNodeVo[];
  levelEnd: number;
  levelOpen: boolean;
  levelSource: 'dept' | 'manager';
  levelStart: number;
  levelUnbounded: boolean;
  listeners: ListenerVo[];
  name: string;
  nameError: string;
  nameMap: Record<string, string>;
  nodeEventLabel: string;
  openLevelDialog: () => void;
  openSelect: (tab?: string) => void;
  permissionError: string;
  permissionLabel: (flag: string) => string;
  remindOptions: { label: string; value: string }[];
  remindValues: string[];
  rejectOptions: { label: string; value: string }[];
  rejectTo: string | undefined;
  removeFlag: (index: number) => void;
  rows: ListenerRow[];
  timeoutAction: 'autoPass' | 'suspend' | 'transferTo' | null;
  timeoutActionDescription: () => string;
  timeoutActionError: string;
  timeoutActionOptions: { label: string; value: string }[];
  timeoutTransferTo: string;
  unknownExtList: ChildNodeVo[];
  validate: () => Promise<boolean>;
  voteError: string;
  voteType: VoteType;
  voteTypeOptions: { label: string; value: VoteType }[];
  voteValue: string;
}

/** 将组合式状态铺平为可注入上下文，保留响应式读取 */
export function createApprovalNodeState(
  rest: object,
  disabled: () => boolean,
  nameMap: () => Record<string, string>,
): ApprovalNodeContext {
  return reactive({
    ...rest,
    get disabled() {
      return disabled();
    },
    get nameMap() {
      return nameMap();
    },
    permissionLabel: (flag: string) => permissionFlagLabel(flag, nameMap()),
  }) as unknown as ApprovalNodeContext;
}

export const APPROVAL_NODE_KEY: InjectionKey<ApprovalNodeContext> =
  Symbol('approval-node');

export function useApprovalNodeContext(): ApprovalNodeContext {
  const context = inject(APPROVAL_NODE_KEY);
  if (!context) {
    throw new Error(
      'useApprovalNodeContext must be used within ApprovalNodePanel',
    );
  }
  return context;
}
