import type {
  AiEdgeKind,
  AiNodeComponentDescriptor,
  AiOrchestrationCompileIssue,
  AiOrchestrationCompileResult,
  AiWorkflowDsl,
  AiWorkflowEdge,
  AiWorkflowNode,
} from '@mud/contracts/ai';

import type { ComputedRef, Ref } from 'vue';

/** 组件分组：分类名 + 该分类下的组件描述符（顺序即调色板展示顺序） */
export interface WorkflowComponentGroup {
  category: string;
  items: AiNodeComponentDescriptor[];
}

/** 变量表条目：变量名 + 后端下发的类型标注 */
export interface WorkflowVariableEntry {
  key: string;
  type?: string;
}

/** 编排编辑状态对外契约：页面只依赖本接口，不接触内部 ref 结构 */
export interface WorkflowEditorApi {
  readonly categories: ComputedRef<WorkflowComponentGroup[]>;
  readonly compileError: Ref<string>;
  readonly compiling: Ref<boolean>;
  readonly componentsLoadFailed: Ref<boolean>;
  readonly componentsReady: Ref<boolean>;
  readonly descriptorOf: (
    type: string,
  ) => AiNodeComponentDescriptor | undefined;
  readonly edgeKindOptions: ComputedRef<{ label: string; value: AiEdgeKind }[]>;
  readonly issues: Ref<AiOrchestrationCompileIssue[]>;
  readonly lastResult: Ref<AiOrchestrationCompileResult | null>;
  readonly nodeOptions: ComputedRef<{ label: string; value: string }[]>;
  readonly selectNode: (nodeId: string) => void;
  readonly selectedNode: ComputedRef<AiWorkflowNode | undefined>;
  readonly selectedNodeId: Ref<string>;
  readonly setNodeDisplayName: (displayName: null | string) => void;
  readonly setNodeName: (name: string) => void;
  readonly setNodeParams: (
    nodeId: string,
    params: null | Record<string, unknown>,
  ) => void;
  readonly addEdge: (from: string, to: string, kind: AiEdgeKind) => boolean;
  readonly addNode: (type: string) => void;
  readonly compile: () => Promise<void>;
  readonly loadComponents: () => Promise<void>;
  readonly removeEdge: (index: number) => void;
  readonly removeNode: (nodeId: string) => void;
  readonly updateEdge: (index: number, patch: Partial<AiWorkflowEdge>) => void;
  readonly variablesEntries: ComputedRef<WorkflowVariableEntry[]>;
  readonly workflow: ComputedRef<AiWorkflowDsl | null>;
}
