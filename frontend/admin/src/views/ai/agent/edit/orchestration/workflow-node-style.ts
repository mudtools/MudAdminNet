import type { AiEdgeKind, AiWorkflowNode } from '@mud/contracts/ai';

import type { Component } from 'vue';

import {
  AuditOutlined,
  BookOutlined,
  BranchesOutlined,
  CodeOutlined,
  DashboardOutlined,
  FlagOutlined,
  FormOutlined,
  FunctionOutlined,
  MessageOutlined,
  PartitionOutlined,
  RetweetOutlined,
  RobotOutlined,
  TagsOutlined,
  ThunderboltOutlined,
  ToolOutlined,
} from '@antdv-next/icons';

export const NODE_WIDTH = 224;
export const NODE_HEIGHT = 112;
export const PORT_Y_OFFSET = 48;

/** 与后端 AiGateConditions.GateTypes 一致的分支门类型：出边只允许 branch */
const GATE_TYPES = new Set(['Categorize', 'Condition', 'Scored', 'Switch']);
const MACRO_TYPES = new Set(['Loop', 'Parallel']);

export function isGateType(type: string): boolean {
  return GATE_TYPES.has(type);
}

export function isMacroType(type: string): boolean {
  return MACRO_TYPES.has(type);
}

export function nodeTypeIcon(type: string): Component {
  switch (type) {
    case 'Agent':
    case 'LLM':
    case 'Llm': {
      return RobotOutlined;
    }
    case 'Approval': {
      return AuditOutlined;
    }
    case 'Begin': {
      return FlagOutlined;
    }
    case 'Categorize': {
      return TagsOutlined;
    }
    case 'Code': {
      return CodeOutlined;
    }
    case 'Condition':
    case 'Switch': {
      return BranchesOutlined;
    }
    case 'Loop': {
      return RetweetOutlined;
    }
    case 'Message': {
      return MessageOutlined;
    }
    case 'Parallel': {
      return PartitionOutlined;
    }
    case 'Retrieval': {
      return BookOutlined;
    }
    case 'Scored': {
      return DashboardOutlined;
    }
    case 'Tool': {
      return ToolOutlined;
    }
    case 'UserFillUp': {
      return FormOutlined;
    }
    case 'Variable': {
      return FunctionOutlined;
    }
    default: {
      return ThunderboltOutlined;
    }
  }
}

export function nodeAccentColor(type: string): string {
  switch (type) {
    case 'Agent':
    case 'LLM':
    case 'Llm': {
      return '#4f46e5';
    }
    case 'Approval':
    case 'UserFillUp': {
      return '#ea580c';
    }
    case 'Begin':
    case 'Message': {
      return '#16a34a';
    }
    case 'Code':
    case 'Tool': {
      return '#d97706';
    }
    case 'Loop':
    case 'Parallel': {
      return '#0891b2';
    }
    case 'Retrieval': {
      return '#0284c7';
    }
    default: {
      return isGateType(type) ? '#9333ea' : '#64748b';
    }
  }
}

function truncate(value: string, max = 32): string {
  const text = value.replaceAll(/\s+/g, ' ').trim();
  return text.length > max ? `${text.slice(0, max)}…` : text;
}

/** 画布卡片副标题：只提取参数值做展示摘要，不生成或复制参数 schema */
export function summarizeNode(node: AiWorkflowNode): string {
  const params = node.params ?? {};
  const text = (key: string) =>
    typeof params[key] === 'string' ? (params[key] as string).trim() : '';
  switch (node.type) {
    case 'Agent':
    case 'LLM':
    case 'Llm': {
      return text('modelKey');
    }
    case 'Code': {
      return text('lang');
    }
    case 'Message': {
      return truncate(text('template'));
    }
    case 'Retrieval': {
      const ids = Array.isArray(params.knowledgeIds)
        ? params.knowledgeIds.length
        : 0;
      return ids > 0 ? `knowledgeIds: ${ids}` : '';
    }
    case 'Switch': {
      return truncate(text('source'));
    }
    case 'Tool': {
      return text('toolName');
    }
    default: {
      return text('text') || text('formTitle') || text('title');
    }
  }
}

export function defaultEdgeKind(sourceType: string): AiEdgeKind {
  return isGateType(sourceType) ? 'branch' : 'sequential';
}

export function edgeVisual(kind: AiEdgeKind, selected: boolean) {
  if (selected) {
    return { color: '#1677ff', dash: undefined, marker: 'selected' };
  }
  if (kind === 'branch') {
    return { color: '#9333ea', dash: undefined, marker: 'branch' };
  }
  if (kind === 'fan_out' || kind === 'fan_in') {
    return {
      color: '#0284c7',
      dash: kind === 'fan_in' ? '6 4' : undefined,
      marker: 'parallel',
    };
  }
  return { color: '#94a3b8', dash: undefined, marker: 'default' };
}

/** 分支门初始出边条件：已有无条件默认边时生成非空条件，避免多条默认边编译失败 */
export function defaultBranchCondition(
  sourceType: string,
  siblingConditions: Array<null | string | undefined>,
): null | string {
  const supported = ['Condition', 'Scored', 'Switch', 'Categorize'];
  if (!supported.includes(sourceType)) {
    return null;
  }
  const hasDefault = siblingConditions.some(
    (item) => item === null || item === undefined || item === '',
  );
  if (!hasDefault) {
    return null;
  }
  if (sourceType === 'Condition') {
    return 'true';
  }
  const count = siblingConditions.length + 1;
  if (sourceType === 'Scored') {
    return `band ${(count - 1) * 20}..${count * 20}`;
  }
  return sourceType === 'Switch' ? `eq "value${count}"` : `kw key${count}`;
}
