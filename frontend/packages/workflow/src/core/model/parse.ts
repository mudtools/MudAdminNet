/* eslint-disable @typescript-eslint/no-non-null-assertion -- 解析前已对节点存在性与结构做显式校验 */
/**
 * DefJson → FlowDocument 归一化。
 *
 * 结构损坏属于阻断错误：抛出 FlowParseError，由页面展示诊断并提示重新搭建；
 * 无节点的空定义（新建流程/历史空壳）不算损坏，返回带定义元信息的空白草稿。
 */
import type {
  DefJson,
  NodeJson,
  SkipJson,
  WorkflowBusinessFormDescriptor,
  WorkflowFormBinding,
} from '@mud/contracts/workflow';

import type {
  ApprovalStep,
  AutomationAction,
  Branch,
  BranchStep,
  CollaborativeWay,
  FlowDocument,
  FlowStep,
  GatewayKind,
  NodeKind,
  VoteRule,
} from './types.js';

import {
  normalizeFormBinding,
  validateBusinessFormDescriptor,
} from '../form-binding.js';
import {
  collaborativeWayFromRatio,
  hasNodeEvent,
  parseNodeRatio,
  parsePermissionFlag,
  pickNodeEvent,
} from '../property-format.js';
import { createEmptyDocument } from './types.js';

export interface ParseIssue {
  message: string;
  nodeCode?: string;
}

export class FlowParseError extends Error {
  public readonly issues: ParseIssue[];

  constructor(issues: ParseIssue[]) {
    super(issues.map((issue) => issue.message).join('；'));
    this.name = 'FlowParseError';
    this.issues = issues;
  }
}

interface ParseContext {
  consumed: Set<string>;
  inPassCount: Map<string, number>;
  nodes: Map<string, NodeJson>;
}

export function parseDefinition(def: DefJson): FlowDocument {
  const legacy = def as DefJson & { formCustom?: unknown; formPath?: unknown };
  if (
    def.formBinding === undefined &&
    (legacy.formCustom !== undefined || legacy.formPath !== undefined)
  ) {
    throw new FlowParseError([
      {
        message:
          '定义级表单绑定错误：缺少结构化表单绑定，且存在已废弃的表单文本字段',
      },
    ]);
  }
  const normalized = normalizeFormBinding(def.formBinding);
  if (normalized.error) {
    throw new FlowParseError([
      { message: `定义级表单绑定错误：${normalized.error}` },
    ]);
  }
  const formBinding = normalized.binding;
  const nodeList = def.nodeList ?? [];
  if (nodeList.length === 0) {
    // 无节点定义（新建流程/历史空壳）不是损坏数据：返回带定义元信息的空白草稿。
    // 若在此抛错，设计器会退化成无 id 草稿，随后「保存」会另建一条新定义、表单绑定随刷新丢失。
    return emptyDocumentOf(def, formBinding);
  }

  const nodes = new Map<string, NodeJson>();
  for (const node of nodeList) {
    const code = node.nodeCode;
    if (!code)
      throw new FlowParseError([{ message: '存在缺少 nodeCode 的节点' }]);
    if (nodes.has(code)) {
      throw new FlowParseError([
        { message: `节点编码重复：${code}`, nodeCode: code },
      ]);
    }
    parseNodeFormBinding(node);
    nodes.set(code, node);
  }

  const startNodes = nodeList.filter((node) => node.nodeType === 0);
  if (startNodes.length !== 1) {
    throw new FlowParseError([
      {
        message: `流程必须且只能有一个开始节点（当前 ${startNodes.length} 个）`,
      },
    ]);
  }
  const start = startNodes[0]!;
  const startOut = passSkips(start);
  if (startOut.length !== 1 || !startOut[0]!.nextNodeCode) {
    throw new FlowParseError([
      {
        message: '开始节点必须且只能有一条审批通过跳转',
        nodeCode: start.nodeCode,
      },
    ]);
  }

  const applicantCode = startOut[0]!.nextNodeCode!;
  const applicantNode = nodes.get(applicantCode);
  if (!applicantNode || applicantNode.nodeType !== 1) {
    throw new FlowParseError([
      {
        message: '开始节点的审批通过目标必须是中间节点（发起人）',
        nodeCode: applicantCode,
      },
    ]);
  }

  const endNodes = nodeList.filter((node) => node.nodeType === 2);
  if (endNodes.length !== 1) {
    throw new FlowParseError([
      { message: `流程必须且只能有一个结束节点（当前 ${endNodes.length} 个）` },
    ]);
  }

  const inPassCount = new Map<string, number>();
  for (const node of nodeList) {
    for (const skip of passSkips(node)) {
      const target = skip.nextNodeCode;
      if (target) inPassCount.set(target, (inPassCount.get(target) ?? 0) + 1);
    }
  }

  const context: ParseContext = {
    consumed: new Set<string>([applicantCode, start.nodeCode!]),
    inPassCount,
    nodes,
  };

  const applicantOut = passSkips(applicantNode);
  if (applicantOut.length > 1) {
    throw new FlowParseError([
      {
        message: '发起人节点存在多路审批通过跳转，旧结构不受支持',
        nodeCode: applicantCode,
      },
    ]);
  }

  const steps: FlowStep[] = [];
  const firstCode = applicantOut[0]?.nextNodeCode ?? null;
  if (firstCode) {
    const body = parseSequence(firstCode, context, 0);
    steps.push(...body.steps);
  }

  const startExt = parseExt(start.ext);
  const descriptor = parseBusinessDescriptorSnapshot(
    startExt?.BusinessFormDescriptor,
    formBinding,
    start.nodeCode,
  );
  if (descriptor) startExt!.BusinessFormDescriptor = descriptor;
  const applicantBinding = parseNodeFormBinding(applicantNode);

  return {
    id: def.id === null || def.id === undefined ? null : String(def.id),
    flowCode: def.flowCode ?? '',
    flowName: def.flowName ?? '',
    modelValue: 'MIMIC',
    category: def.category,
    icon: def.icon ?? undefined,
    color: def.color ?? undefined,
    description: def.description ?? undefined,
    formBinding,
    designRevision: def.designRevision ?? '0',
    definitionStatus:
      def.definitionStatus ?? definitionStatusFromPublish(def.isPublish),
    canEdit:
      def.canEdit ??
      (def.definitionStatus
        ? def.definitionStatus.toLowerCase() === 'draft'
        : def.isPublish !== 1 && def.isPublish !== 9),
    formDesign: def.formDesign,
    listenerType: def.listenerType,
    listenerPath: def.listenerPath,
    ext: def.ext,
    startExt,
    startListenerType: start.listenerType,
    startListenerPath: start.listenerPath,
    ...(hasNodeEvent(start as unknown as Record<string, unknown>)
      ? {
          startEvent: pickNodeEvent(
            start as unknown as Record<string, unknown>,
          ),
        }
      : {}),
    version: def.version,
    isPublish: def.isPublish,
    startCode: start.nodeCode!,
    endCode: endNodes[0]!.nodeCode!,
    applicant: {
      id: applicantCode,
      name: applicantNode.nodeName ?? '发起人',
      permissionFlag: parsePermissionFlag(applicantNode.permissionFlag).filter(
        Boolean,
      ),
      ...(applicantBinding === undefined
        ? {}
        : { formBinding: applicantBinding }),
      listenerType: applicantNode.listenerType,
      listenerPath: applicantNode.listenerPath,
      ext: parseExt(applicantNode.ext),
      ...(hasNodeEvent(applicantNode as unknown as Record<string, unknown>)
        ? {
            event: pickNodeEvent(
              applicantNode as unknown as Record<string, unknown>,
            ),
          }
        : {}),
    },
    steps,
  };
}

/**
 * 无节点定义的空白草稿：保留主键与基础信息（名称/编码/分类/表单绑定），
 * 节点编码沿用 serializeDocument 的默认值（start / apply / end），首次保存即可补齐骨架。
 * @param def 后端 query-def 返回的定义 JSON
 */
function emptyDocumentOf(
  def: DefJson,
  formBinding: FlowDocument['formBinding'],
): FlowDocument {
  const draft = createEmptyDocument();
  return {
    ...draft,
    id: def.id === null || def.id === undefined ? null : String(def.id),
    flowCode: def.flowCode ?? '',
    flowName: def.flowName ?? '',
    category: def.category,
    icon: def.icon ?? undefined,
    color: def.color ?? undefined,
    description: def.description ?? undefined,
    formBinding,
    designRevision: def.designRevision ?? '0',
    definitionStatus:
      def.definitionStatus ?? definitionStatusFromPublish(def.isPublish),
    canEdit:
      def.canEdit ??
      (def.definitionStatus
        ? def.definitionStatus.toLowerCase() === 'draft'
        : def.isPublish !== 1 && def.isPublish !== 9),
    formDesign: def.formDesign,
    listenerType: def.listenerType,
    listenerPath: def.listenerPath,
    ext: def.ext,
    version: def.version,
    isPublish: def.isPublish,
  };
}

function definitionStatusFromPublish(status?: number): string {
  if (status === 1) return 'published';
  if (status === 9) return 'invalid';
  return 'draft';
}

function parseNodeFormBinding(
  node: NodeJson,
): null | undefined | WorkflowFormBinding {
  if (node.formBinding === undefined) return undefined;
  const normalized = normalizeFormBinding(node.formBinding);
  if (normalized.error) {
    throw new FlowParseError([
      {
        message: `节点「${node.nodeName ?? node.nodeCode ?? '未命名'}」表单绑定错误：${normalized.error}`,
        nodeCode: node.nodeCode,
      },
    ]);
  }
  return normalized.binding;
}

function parseBusinessDescriptorSnapshot(
  raw: unknown,
  binding: FlowDocument['formBinding'],
  nodeCode?: string,
): undefined | WorkflowBusinessFormDescriptor {
  if (raw === undefined) return undefined;
  let value: unknown = raw;
  if (typeof raw === 'string') {
    try {
      value = JSON.parse(raw);
    } catch {
      throw new FlowParseError([
        {
          message: '开始节点业务表单描述符不是合法 JSON',
          nodeCode,
        },
      ]);
    }
  }
  const error = validateBusinessFormDescriptor(
    value,
    binding?.kind === 'BUSINESS' ? binding.route : undefined,
  );
  if (error) {
    throw new FlowParseError([
      { message: `开始节点业务表单描述符错误：${error}`, nodeCode },
    ]);
  }
  return value as WorkflowBusinessFormDescriptor;
}

interface SequenceResult {
  steps: FlowStep[];
  stopCode: null | string;
}

function parseSequence(
  startCode: string,
  context: ParseContext,
  depth: number,
): SequenceResult {
  if (depth > 20) {
    throw new FlowParseError([{ message: '流程嵌套层级过深，疑似存在环路' }]);
  }
  const steps: FlowStep[] = [];
  let code: null | string = startCode;

  while (code) {
    const node = context.nodes.get(code);
    if (!node) {
      throw new FlowParseError([
        { message: `跳转目标节点不存在：${code}`, nodeCode: code },
      ]);
    }
    if (node.nodeType === 2) {
      return { steps, stopCode: code };
    }

    if (node.nodeType === 1) {
      if (isDecisionNode(node)) {
        const decision = parseDecision(node, context, depth);
        steps.push(decision.step);
        if (decision.stopCode) {
          return { steps, stopCode: decision.stopCode };
        }
        code = decision.nextCode;
        continue;
      }
      assertNotConsumed(node, context);
      context.consumed.add(code);
      steps.push(parseApproval(node));
      const out = passSkips(node);
      if (out.length > 1) {
        throw new FlowParseError([
          {
            message: `审批节点「${node.nodeName ?? code}」存在多路审批通过跳转，旧结构不受支持`,
            nodeCode: code,
          },
        ]);
      }
      const next = out[0]?.nextNodeCode;
      if (!next) {
        throw new FlowParseError([
          {
            message: `审批节点「${node.nodeName ?? code}」没有审批通过跳转`,
            nodeCode: code,
          },
        ]);
      }
      code = next;
      continue;
    }

    if (isGateway(node)) {
      if (isGatewayEnd(node, context)) {
        return { steps, stopCode: code };
      }
      assertNotConsumed(node, context);
      const gateway = parseGateway(node, context, depth);
      steps.push(gateway.step);
      if (gateway.stopCode) {
        return { steps, stopCode: gateway.stopCode };
      }
      code = gateway.nextCode;
      continue;
    }

    throw new FlowParseError([
      {
        message: `不支持的节点类型 ${String(node.nodeType)}（节点「${node.nodeName ?? code}」）`,
        nodeCode: code,
      },
    ]);
  }

  return { steps, stopCode: null };
}

interface GatewayResult {
  nextCode: null | string;
  step: BranchStep;
  stopCode: null | string;
}

function parseGateway(
  node: NodeJson,
  context: ParseContext,
  depth: number,
): GatewayResult {
  const out = passSkips(node);
  if (out.length < 2) {
    throw new FlowParseError([
      {
        message: `分支网关「${node.nodeName ?? node.nodeCode}」至少需要两条分支`,
        nodeCode: node.nodeCode,
      },
    ]);
  }
  const code = node.nodeCode!;
  context.consumed.add(code);

  const branches: Branch[] = [];
  let joinCode: null | string = null;

  out.forEach((skip, index) => {
    const target = skip.nextNodeCode;
    if (!target) {
      throw new FlowParseError([
        { message: '分支跳转缺少目标节点', nodeCode: code },
      ]);
    }
    const body = parseSequence(target, context, depth + 1);
    if (!body.stopCode) {
      throw new FlowParseError([
        {
          message: `第 ${index + 1} 条分支未汇聚到网关结束节点或流程结束`,
          nodeCode: code,
        },
      ]);
    }
    if (joinCode && joinCode !== body.stopCode) {
      throw new FlowParseError([
        {
          message: '分支未在唯一节点汇聚，旧结构不受支持',
          nodeCode: code,
        },
      ]);
    }
    joinCode = body.stopCode;
    branches.push({
      id: `${code}__branch_${index}`,
      name: skip.skipName || `分支${index + 1}`,
      condition: skip.skipCondition ?? '',
      steps: body.steps,
    });
  });

  const joinNode = context.nodes.get(joinCode!);
  if (!joinNode) {
    throw new FlowParseError([
      {
        message: `分支汇聚节点不存在：${joinCode}`,
        nodeCode: joinCode ?? undefined,
      },
    ]);
  }

  if (joinNode.nodeType === 2) {
    return {
      nextCode: null,
      stopCode: joinCode,
      step: {
        kind: 'branch',
        id: code,
        gateway: gatewayKind(node),
        branches,
        startCode: code,
        endCode: joinCode!,
      },
    };
  }

  if (joinNode.nodeType !== node.nodeType || !isGatewayEnd(joinNode, context)) {
    throw new FlowParseError([
      {
        message: '分支汇聚节点不是同类型网关结束节点，旧结构不受支持',
        nodeCode: joinNode.nodeCode,
      },
    ]);
  }
  context.consumed.add(joinCode!);
  const joinOut = passSkips(joinNode);
  if (joinOut.length > 1) {
    throw new FlowParseError([
      {
        message: `网关结束节点「${joinNode.nodeName ?? joinCode}」存在多路审批通过跳转`,
        nodeCode: joinCode!,
      },
    ]);
  }
  const nextCode = joinOut[0]?.nextNodeCode ?? null;
  if (!nextCode) {
    throw new FlowParseError([
      {
        message: `网关结束节点「${joinNode.nodeName ?? joinCode}」没有审批通过跳转`,
        nodeCode: joinCode!,
      },
    ]);
  }

  return {
    nextCode,
    stopCode: null,
    step: {
      kind: 'branch',
      id: code,
      gateway: gatewayKind(node),
      branches,
      startCode: code,
      endCode: joinCode!,
    },
  };
}

interface DecisionRuleJson {
  target?: string;
  then?: { expression?: string; variable?: string }[];
  when?: string;
}

/** 规则集：单个 between 节点 + 每条规则一条出边，分支体汇聚到串行网关结束节点 */
function parseDecision(
  node: NodeJson,
  context: ParseContext,
  depth: number,
): GatewayResult {
  const code = node.nodeCode!;
  assertNotConsumed(node, context);
  context.consumed.add(code);
  const label = node.nodeName ?? code;
  const out = passSkips(node);
  const rules = readDecisionRules(node);
  if (rules.length < 2) {
    throw new FlowParseError([
      {
        message: `规则集节点「${label}」至少需要一条条件规则与一条 else 规则`,
        nodeCode: code,
      },
    ]);
  }
  if (out.length !== rules.length) {
    throw new FlowParseError([
      {
        message: `规则集节点「${label}」规则数与审批通过跳转数不一致`,
        nodeCode: code,
      },
    ]);
  }
  const edgeTargets = new Set<string>();
  for (const skip of out) {
    const target = skip.nextNodeCode!;
    if (edgeTargets.has(target)) {
      throw new FlowParseError([
        {
          message: `规则集节点「${label}」存在重复的出边目标：${target}`,
          nodeCode: code,
        },
      ]);
    }
    edgeTargets.add(target);
  }

  const branches: Branch[] = [];
  let joinCode: null | string = null;

  rules.forEach((rule, index) => {
    const target = (rule.target ?? '').trim();
    if (!target || !edgeTargets.has(target)) {
      throw new FlowParseError([
        {
          message: `规则集节点「${label}」第 ${index + 1} 条规则的跳转目标不存在`,
          nodeCode: code,
        },
      ]);
    }
    const body = parseSequence(target, context, depth + 1);
    if (!body.stopCode) {
      throw new FlowParseError([
        {
          message: `规则集节点「${label}」第 ${index + 1} 条规则未汇聚到网关结束节点或流程结束`,
          nodeCode: code,
        },
      ]);
    }
    if (joinCode && joinCode !== body.stopCode) {
      throw new FlowParseError([
        {
          message: '规则集各规则未在唯一节点汇聚，旧结构不受支持',
          nodeCode: code,
        },
      ]);
    }
    joinCode = body.stopCode;
    const when = (rule.when ?? '').trim();
    const assignments = (rule.then ?? [])
      .map((item) => ({
        variable: (item.variable ?? '').trim(),
        expression: item.expression ?? '',
      }))
      .filter((item) => item.variable || item.expression);
    branches.push({
      id: `${code}__rule_${index}`,
      name: when ? `规则${index + 1}` : 'else',
      condition: rule.when ?? '',
      ...(assignments.length > 0 ? { assignments } : {}),
      steps: body.steps,
    });
  });

  const declared = new Set(rules.map((rule) => (rule.target ?? '').trim()));
  for (const skip of out) {
    const target = skip.nextNodeCode!;
    if (!declared.has(target)) {
      throw new FlowParseError([
        {
          message: `规则集节点「${label}」存在未声明的跳转：${target}`,
          nodeCode: code,
        },
      ]);
    }
  }

  const joinNode = context.nodes.get(joinCode!);
  if (!joinNode) {
    throw new FlowParseError([
      {
        message: `规则集汇聚节点不存在：${joinCode}`,
        nodeCode: joinCode ?? undefined,
      },
    ]);
  }

  const step = (endCode: string): BranchStep => ({
    kind: 'branch',
    id: code,
    gateway: 'serial',
    decision: true,
    name: node.nodeName || '规则集',
    branches,
    startCode: code,
    endCode,
  });

  if (joinNode.nodeType === 2) {
    return { nextCode: null, stopCode: joinCode, step: step(joinCode!) };
  }

  if (joinNode.nodeType !== 3 || !isGatewayEnd(joinNode, context)) {
    throw new FlowParseError([
      {
        message: '规则集汇聚节点必须是串行网关结束节点，旧结构不受支持',
        nodeCode: joinNode.nodeCode,
      },
    ]);
  }
  context.consumed.add(joinCode!);
  const joinOut = passSkips(joinNode);
  if (joinOut.length !== 1 || !joinOut[0]!.nextNodeCode) {
    throw new FlowParseError([
      {
        message: `规则集汇聚节点「${joinNode.nodeName ?? joinCode}」必须且只能有一条审批通过跳转`,
        nodeCode: joinCode!,
      },
    ]);
  }

  return {
    nextCode: joinOut[0]!.nextNodeCode!,
    stopCode: null,
    step: step(joinCode!),
  };
}

function isDecisionNode(node: NodeJson): boolean {
  const raw = parseExt(node.ext)?.NodeKindEnum;
  const text = String((Array.isArray(raw) ? raw[0] : raw) ?? '')
    .trim()
    .toLowerCase();
  return text === 'decision';
}

function readDecisionRules(node: NodeJson): DecisionRuleJson[] {
  const label = node.nodeName ?? node.nodeCode;
  const raw = parseExt(node.ext)?.DecisionEnum;
  if (typeof raw !== 'string' || !raw.trim()) {
    throw new FlowParseError([
      {
        message: `规则集节点「${label}」缺少规则配置`,
        nodeCode: node.nodeCode,
      },
    ]);
  }
  let parsed: unknown;
  try {
    parsed = JSON.parse(raw);
  } catch {
    throw new FlowParseError([
      {
        message: `规则集节点「${label}」规则配置不是合法 JSON`,
        nodeCode: node.nodeCode,
      },
    ]);
  }
  if (!Array.isArray(parsed)) {
    throw new FlowParseError([
      {
        message: `规则集节点「${label}」规则配置必须是数组`,
        nodeCode: node.nodeCode,
      },
    ]);
  }
  return parsed as DecisionRuleJson[];
}

function parseApproval(node: NodeJson): ApprovalStep {
  const ratio = node.nodeRatio;
  const way = wayFromRatio(ratio);
  const vote = way === 'vote' ? parseVote(ratio) : undefined;
  const rejectTo = node.anyNodeSkip || firstRejectTarget(node) || undefined;
  const ext = parseExt(node.ext);
  const nodeKind = readNodeKind(ext);
  const step: ApprovalStep = {
    kind: 'approval',
    id: node.nodeCode!,
    name: node.nodeName || '审批人',
    permissionFlag: parsePermissionFlag(node.permissionFlag).filter(Boolean),
    collaborativeWay: way,
  };
  const formBinding = parseNodeFormBinding(node);
  if (formBinding !== undefined) step.formBinding = formBinding;
  if (nodeKind !== 'approval') step.nodeKind = nodeKind;
  if (nodeKind === 'automation') {
    step.automation = parseAutomation(ext?.AutomationEnum);
  }
  if (vote) step.vote = vote;
  if (rejectTo) step.rejectTo = rejectTo;
  if (ext) step.ext = ext;
  if (node.listenerType) step.listenerType = node.listenerType;
  if (node.listenerPath) step.listenerPath = node.listenerPath;
  // 事件字段只透传不编辑：不读取的话，保存时必然丢失
  if (hasNodeEvent(node as unknown as Record<string, unknown>)) {
    step.event = pickNodeEvent(node as unknown as Record<string, unknown>);
  }
  return step;
}

function wayFromRatio(nodeRatio?: string): CollaborativeWay {
  const way = collaborativeWayFromRatio(nodeRatio);
  if (way === '4') return 'sequence';
  if (way === '3') return 'countersign';
  if (way === '2') return 'vote';
  return 'or';
}

function parseVote(nodeRatio?: string): undefined | VoteRule {
  const parts = parseNodeRatio(nodeRatio);
  switch (parts.nodeRatioType) {
    case 'default':
    case 'snel':
    case 'spel': {
      return {
        type: 'expression',
        value: `${parts.nodeRatioType}@@${parts.nodeRatioValue}`,
      };
    }
    case 'passCount':
    case 'rejectCount': {
      return { type: parts.nodeRatioType, value: parts.nodeRatioValue };
    }
    case 'passRatio': {
      return { type: 'ratio', value: parts.nodeRatioValue };
    }
    default: {
      return undefined;
    }
  }
}

/** 这些扩展值本身就是 JSON 字符串，不能按逗号拆分 */
const JSON_EXT_CODES = new Set([
  'AutomationEnum',
  'BusinessFormDescriptor',
  'DecisionEnum',
  'FormFieldPermissionEnum',
]);

export function parseExt(raw?: string): Record<string, unknown> | undefined {
  if (!raw) return undefined;
  try {
    const list = JSON.parse(raw) as { code?: string; value?: unknown }[];
    if (!Array.isArray(list)) return undefined;
    const ext: Record<string, unknown> = {};
    for (const item of list) {
      if (!item?.code) continue;
      const value = item.value;
      const text = String(value ?? '');
      ext[item.code] =
        !JSON_EXT_CODES.has(item.code) && text.includes(',')
          ? text.split(',')
          : value;
    }
    return Object.keys(ext).length > 0 ? ext : undefined;
  } catch {
    return undefined;
  }
}

function readNodeKind(ext?: Record<string, unknown>): NodeKind {
  const raw = ext?.NodeKindEnum;
  const text = (Array.isArray(raw) ? raw[0] : raw) ?? '';
  const value = String(text).trim().toLowerCase();
  if (value === 'cc' || value === 'recipient' || value === 'automation') {
    return value;
  }
  return value === 'subprocess' ? 'subProcess' : 'approval';
}

function parseAutomation(raw: unknown): AutomationAction[] | undefined {
  if (typeof raw !== 'string') return undefined;
  if (!raw.trim()) return [];
  try {
    const list = JSON.parse(raw) as unknown;
    // 损坏或形状错误的原文保留在 step.ext 中；用户未编辑动作时序列化不得覆盖。
    return Array.isArray(list) ? (list as AutomationAction[]) : undefined;
  } catch {
    return undefined;
  }
}

function firstRejectTarget(node: NodeJson): string | undefined {
  const reject = (node.skipList ?? []).find(
    (skip) => (skip.skipType ?? '').toUpperCase() === 'REJECT',
  );
  return reject?.nextNodeCode;
}

function passSkips(node: NodeJson): SkipJson[] {
  return (node.skipList ?? []).filter((skip) => {
    const type = (skip.skipType ?? 'PASS').toUpperCase();
    return type === 'PASS' && Boolean(skip.nextNodeCode);
  });
}

function isGateway(node: NodeJson): boolean {
  return node.nodeType === 3 || node.nodeType === 4 || node.nodeType === 5;
}

function gatewayKind(node: NodeJson): GatewayKind {
  if (node.nodeType === 4) return 'parallel';
  if (node.nodeType === 5) return 'inclusive';
  return 'serial';
}

function isGatewayEnd(node: NodeJson, context: ParseContext): boolean {
  if (!isGateway(node)) return false;
  const code = node.nodeCode!;
  return (
    (context.inPassCount.get(code) ?? 0) >= 2 && passSkips(node).length === 1
  );
}

function assertNotConsumed(node: NodeJson, context: ParseContext): void {
  const code = node.nodeCode!;
  if (context.consumed.has(code)) {
    throw new FlowParseError([
      {
        message: `节点「${node.nodeName ?? code}」被重复引用或存在跨分支连线，旧结构不受支持`,
        nodeCode: code,
      },
    ]);
  }
}
