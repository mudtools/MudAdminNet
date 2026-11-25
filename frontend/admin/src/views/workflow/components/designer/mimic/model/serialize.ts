/**
 * FlowDocument → DefJson 序列化。
 *
 * 保持后端契约：合成 start/between/gateway/end，生成 PASS 跳转，
 * 驳回只写 anyNodeSkip，不生成 REJECT 连线。
 */
import type {
  DefJson,
  NodeJson,
  SkipJson,
} from '@/api/workflow/designer/model';

import type {
  ApprovalStep,
  BranchStep,
  FlowDocument,
  FlowStep,
  GatewayKind,
} from './types';

import { joinPermissionFlag } from '../../property/property-format';
import {
  branchEndCode,
  branchStartCode,
  buildCoordinateMap,
  edgeCoordinate,
  nodeCoordinate,
} from './layout';

interface BuiltUnit {
  first: string;
  /** null 表示该单元的分支已直接汇入结束节点，调用方不应再补结束连线 */
  last: null | string;
}

interface EdgeDraft {
  from: string;
  skipCondition?: string;
  skipName?: string;
  to: string;
}

const GATEWAY_NODE_TYPE: Record<GatewayKind, number> = {
  serial: 3,
  parallel: 4,
  inclusive: 5,
};

const GATEWAY_NAME: Record<GatewayKind, string> = {
  serial: '条件分支',
  parallel: '并行分支',
  inclusive: '包含分支',
};

export function serializeDocument(document: FlowDocument): DefJson {
  const coordinates = buildCoordinateMap(document);
  const nodes: NodeJson[] = [];
  const nodeMap = new Map<string, NodeJson>();
  const edges: EdgeDraft[] = [];

  const startCode = document.startCode || 'start';
  const endCode = document.endCode || 'end';
  const applicantCode = document.applicant.id || 'apply';

  function addNode(node: NodeJson): void {
    nodes.push(node);
    if (node.nodeCode) nodeMap.set(node.nodeCode, node);
  }

  function edge(from: string, to: string, meta?: Partial<EdgeDraft>): void {
    edges.push({ from, to, ...meta });
  }

  addNode({
    nodeType: 0,
    nodeCode: startCode,
    nodeName: '开始',
    nodeRatio: '0',
    listenerType: document.startListenerType || undefined,
    listenerPath: document.startListenerPath || undefined,
    ext: serializeExt(document.startExt),
    ...(document.startEvent ?? {}),
    coordinate: nodeCoordinate(coordinates.get(startCode) ?? { x: 600, y: 60 }),
    skipList: [],
  });
  addNode({
    nodeType: 1,
    nodeCode: applicantCode,
    nodeName: document.applicant.name || '发起人',
    permissionFlag:
      joinPermissionFlag(document.applicant.permissionFlag ?? []) || undefined,
    nodeRatio: '0',
    // 定义级在线表单需要把表单 id 落到申请节点：运行时按任务 formPath 加载表单
    formCustom:
      document.formCustom === 'Y'
        ? 'Y'
        : document.applicant.formPath
          ? 'N'
          : undefined,
    formPath:
      document.formCustom === 'Y'
        ? document.formPath || undefined
        : document.applicant.formPath || undefined,
    ext: serializeExt(document.applicant.ext),
    listenerType: document.applicant.listenerType || undefined,
    listenerPath: document.applicant.listenerPath || undefined,
    ...(document.applicant.event ?? {}),
    coordinate: nodeCoordinate(
      coordinates.get(applicantCode) ?? { x: 600, y: 180 },
    ),
    skipList: [],
  });
  edge(startCode, applicantCode);

  const built = buildSequence(document.steps);
  edge(applicantCode, built?.first ?? endCode);
  if (built?.last) edge(built.last, endCode);

  addNode({
    nodeType: 2,
    nodeCode: endCode,
    nodeName: '结束',
    nodeRatio: '0',
    coordinate: nodeCoordinate(coordinates.get(endCode) ?? { x: 600, y: 1000 }),
    skipList: [],
  });

  // 回填跳转
  for (const draft of edges) {
    const source = nodeMap.get(draft.from);
    if (!source) continue;
    const from = coordinates.get(draft.from) ?? { x: 600, y: 60 };
    const to = coordinates.get(draft.to) ?? { x: 600, y: 120 };
    const skip: SkipJson = {
      nowNodeCode: draft.from,
      nextNodeCode: draft.to,
      skipType: 'PASS',
      coordinate: edgeCoordinate(from, to),
    };
    if (draft.skipName) skip.skipName = draft.skipName;
    if (draft.skipCondition) skip.skipCondition = draft.skipCondition;
    source.skipList.push(skip);
  }

  return {
    // 雪花 ID 必须按字符串回传：转 Number 会丢失精度，后端按错误 id 找不到定义
    id: document.id,
    flowCode: document.flowCode,
    flowName: document.flowName,
    modelValue: 'MIMIC',
    category: document.category,
    version: document.version,
    isPublish: document.isPublish,
    formCustom: document.formCustom ?? 'N',
    formPath: document.formPath,
    listenerType: document.listenerType,
    listenerPath: document.listenerPath,
    ext: document.ext,
    nodeList: nodes,
  };

  function buildSequence(steps: FlowStep[]): BuiltUnit | null {
    let first: null | string = null;
    let previous: null | string = null;
    for (const step of steps) {
      const unit =
        step.kind === 'approval' ? buildApproval(step) : buildBranch(step);
      if (previous) edge(previous, unit.first);
      else if (first === null) first = unit.first;
      previous = unit.last;
    }
    return first === null ? null : { first, last: previous };
  }

  function buildApproval(step: ApprovalStep): BuiltUnit {
    const point = coordinates.get(step.id) ?? { x: 600, y: 300 };
    const ext: Record<string, unknown> = { ...(step.ext ?? {}) };
    if (step.nodeKind && step.nodeKind !== 'approval') {
      ext.NodeKindEnum = step.nodeKind;
    } else {
      delete ext.NodeKindEnum;
    }
    if (step.nodeKind === 'automation') {
      // undefined 表示原文损坏或形状错误，尚未被用户编辑：保留 ext 原值，避免静默清空。
      if (step.automation !== undefined) {
        if (step.automation.length > 0) {
          ext.AutomationEnum = JSON.stringify(step.automation);
        } else {
          delete ext.AutomationEnum;
        }
      }
    } else {
      delete ext.AutomationEnum;
    }
    addNode({
      nodeType: 1,
      nodeCode: step.id,
      nodeName: step.name || '审批人',
      permissionFlag:
        joinPermissionFlag(step.permissionFlag ?? []) || undefined,
      nodeRatio: ratioOf(step),
      anyNodeSkip: step.rejectTo || undefined,
      listenerType: step.listenerType || undefined,
      listenerPath: step.listenerPath || undefined,
      // 三态：空表示跟随流程定义级绑定，序列化不写 formCustom（后端按空值回退定义级）
      formCustom: step.formCustom || undefined,
      formPath: step.formCustom ? step.formPath || undefined : undefined,
      ext: serializeExt(ext),
      // 事件四字段原样带回（parse 读取 → serialize 写回，保证往返幂等）
      ...(step.event ?? {}),
      coordinate: nodeCoordinate(point),
      skipList: [],
    });
    return { first: step.id, last: step.id };
  }

  function buildBranch(step: BranchStep): BuiltUnit {
    if (step.decision) return buildDecision(step);
    const gwStart = branchStartCode(step);
    const gwEnd = branchEndCode(step);
    // 分支块后还要继续流转时必须落一个同类型汇聚网关，运行时按到达计数放行下游；
    // 只有汇聚点本身就是流程结束节点（导入的既有定义）时才不合成网关。
    const terminal = gwEnd === endCode;
    const startPoint = coordinates.get(gwStart) ?? { x: 600, y: 300 };
    const endPoint = coordinates.get(gwEnd) ?? { x: 600, y: 420 };

    addNode({
      nodeType: GATEWAY_NODE_TYPE[step.gateway],
      nodeCode: gwStart,
      nodeName: `${GATEWAY_NAME[step.gateway]}开始`,
      nodeRatio: '0',
      coordinate: nodeCoordinate(startPoint),
      skipList: [],
    });
    if (!terminal) {
      addNode({
        nodeType: GATEWAY_NODE_TYPE[step.gateway],
        nodeCode: gwEnd,
        nodeName: `${GATEWAY_NAME[step.gateway]}结束`,
        nodeRatio: '0',
        coordinate: nodeCoordinate(endPoint),
        skipList: [],
      });
    }

    const mergeCode = terminal ? endCode : gwEnd;
    for (const branch of step.branches) {
      const body = buildSequence(branch.steps);
      const meta = {
        skipCondition: branch.condition || undefined,
        skipName: branch.name || undefined,
      };
      if (!body) {
        edge(gwStart, mergeCode, meta);
        continue;
      }
      edge(gwStart, body.first, meta);
      if (body.last) edge(body.last, mergeCode);
    }

    return { first: gwStart, last: terminal ? null : gwEnd };
  }

  /**
   * 规则集：单个 between 节点承载 ext.DecisionEnum（when/target/then），
   * 规则自身就是出边；分支体汇聚到同类型（串行）汇聚网关后继续。
   */
  function buildDecision(step: BranchStep): BuiltUnit {
    const decisionCode = branchStartCode(step);
    const gwEnd = branchEndCode(step);
    const terminal = gwEnd === endCode;
    const mergeCode = terminal ? endCode : gwEnd;
    const bodies = step.branches.map((branch) => buildSequence(branch.steps));

    const rules = step.branches.map((branch, index) => {
      const when = (branch.condition ?? '').trim();
      const assignments = (branch.assignments ?? []).filter(
        (item) => item.variable.trim() || item.expression.trim(),
      );
      return {
        ...(when ? { when } : {}),
        target: bodies[index]?.first ?? mergeCode,
        ...(assignments.length > 0
          ? {
              then: assignments.map((item) => ({
                variable: item.variable.trim(),
                expression: item.expression,
              })),
            }
          : {}),
      };
    });

    addNode({
      nodeType: 1,
      nodeCode: decisionCode,
      nodeName: step.name?.trim() || '规则集',
      nodeRatio: '0',
      ext: serializeExt({
        NodeKindEnum: 'decision',
        DecisionEnum: JSON.stringify(rules),
      }),
      coordinate: nodeCoordinate(
        coordinates.get(decisionCode) ?? { x: 600, y: 300 },
      ),
      skipList: [],
    });
    if (!terminal) {
      addNode({
        nodeType: GATEWAY_NODE_TYPE.serial,
        nodeCode: gwEnd,
        nodeName: '规则集结束',
        nodeRatio: '0',
        coordinate: nodeCoordinate(
          coordinates.get(gwEnd) ?? { x: 600, y: 420 },
        ),
        skipList: [],
      });
    }

    step.branches.forEach((_, index) => {
      const body = bodies[index];
      if (!body) {
        edge(decisionCode, mergeCode);
        return;
      }
      edge(decisionCode, body.first);
      if (body.last) edge(body.last, mergeCode);
    });

    return { first: decisionCode, last: terminal ? null : gwEnd };
  }
}

function ratioOf(step: ApprovalStep): string {
  if (step.collaborativeWay === 'or') return '0';
  if (step.collaborativeWay === 'sequence') return '0@sequence';
  if (step.collaborativeWay === 'countersign') return '100';
  const vote = step.vote;
  if (!vote) return '0';
  switch (vote.type) {
    case 'expression': {
      // 后端按 spel@@/snel@@/default@@ 前缀才识别为表达式，缺前缀会被当成或签，
      // 这里统一补默认前缀，避免静默降级。
      return /^(spel|snel|default)@@/.test(vote.value)
        ? vote.value
        : `spel@@${vote.value}`;
    }
    case 'passCount':
    case 'rejectCount': {
      return `${vote.type}=${vote.value}`;
    }
    case 'ratio': {
      return vote.value || '50';
    }
    default: {
      return '0';
    }
  }
}

export function serializeExt(ext?: Record<string, unknown>): string {
  if (!ext) return '[]';
  const list: { code: string; value: unknown }[] = [];
  for (const [code, raw] of Object.entries(ext)) {
    const value = Array.isArray(raw) ? raw.join(',') : raw;
    if (
      value === undefined ||
      value === null ||
      value === '' ||
      value === 'null' ||
      value === 'undefined'
    ) {
      continue;
    }
    list.push({ code, value });
  }
  return JSON.stringify(list);
}
