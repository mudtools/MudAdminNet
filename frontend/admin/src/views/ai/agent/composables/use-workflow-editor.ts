import type {
  AiEdgeKind,
  AiNodeComponentDescriptor,
  AiOrchestrationCompileIssue,
  AiOrchestrationCompileResult,
  AiWorkflowDsl,
  AiWorkflowEdge,
  AiWorkflowNode,
} from '@mud/contracts/ai';

import type {
  AgentDraftForm,
  AgentDraftTranslate,
} from './agent-draft-context';
import type {
  WorkflowComponentGroup,
  WorkflowEditorApi,
  WorkflowVariableEntry,
} from './workflow-editor-types';

import { computed, ref } from 'vue';

import {
  aiOrchestrationCompile,
  aiOrchestrationComponents,
} from '@/api/ai/orchestration';

/** 与后端 AiWorkflowDsl.SupportedSchemaVersion 对齐（契约禁止运行时常量） */
export const WORKFLOW_SCHEMA_VERSION = 1;

/** 边语义与后端 AiEdgeKinds 一致；顺序即下拉展示顺序 */
const EDGE_KINDS: AiEdgeKind[] = ['sequential', 'branch', 'fan_out', 'fan_in'];

const EDGE_KIND_LABEL_KEYS: Record<AiEdgeKind, string> = {
  sequential: 'edgeKindSequential',
  branch: 'edgeKindBranch',
  fan_out: 'edgeKindFanOut',
  fan_in: 'edgeKindFanIn',
};

interface UseWorkflowEditorOptions {
  form: AgentDraftForm;
  t: AgentDraftTranslate;
}

/**
 * 编排图编辑状态：组件清单、节点增删、边维护与编译回显共用一份实现。
 * 所有变更直接写入 form.workflow（草稿保存时随配置整体提交），不做第二份副本。
 */
export function useWorkflowEditor(
  options: UseWorkflowEditorOptions,
): WorkflowEditorApi {
  const { form, t } = options;

  const components = ref<AiNodeComponentDescriptor[]>([]);
  const componentsLoading = ref(false);
  const componentsReady = ref(false);
  const componentsLoadFailed = ref(false);

  const selectedNodeId = ref('');
  const compiling = ref(false);
  const compileError = ref('');
  const issues = ref<AiOrchestrationCompileIssue[]>([]);
  const lastResult = ref<AiOrchestrationCompileResult | null>(null);

  /** graph 模式尚未建图时兜底出空图，避免渲染层处处判空 */
  function ensureWorkflow(): AiWorkflowDsl {
    if (!form.workflow) {
      form.workflow = {
        schemaVersion: WORKFLOW_SCHEMA_VERSION,
        nodes: [],
        edges: [],
      };
    }
    return form.workflow;
  }

  async function loadComponents() {
    if (componentsReady.value || componentsLoading.value) {
      return;
    }
    componentsLoading.value = true;
    try {
      components.value = (await aiOrchestrationComponents()) ?? [];
      componentsReady.value = true;
      componentsLoadFailed.value = false;
    } catch (error) {
      console.error(error);
      componentsLoadFailed.value = true;
    } finally {
      componentsLoading.value = false;
    }
  }

  const descriptorMap = computed(() => {
    const map = new Map<string, AiNodeComponentDescriptor>();
    for (const item of components.value) {
      map.set(item.type, item);
    }
    return map;
  });

  const categories = computed<WorkflowComponentGroup[]>(() => {
    const groups: WorkflowComponentGroup[] = [];
    const byCategory = new Map<string, AiNodeComponentDescriptor[]>();
    for (const item of components.value) {
      const list = byCategory.get(item.category) ?? [];
      list.push(item);
      byCategory.set(item.category, list);
    }
    // 后端已按分类排序下发，这里保持首次出现顺序，不在前端二次排序
    for (const [category, list] of byCategory) {
      groups.push({ category, items: list });
    }
    return groups;
  });

  const workflow = computed(() => form.workflow ?? null);

  const nodeOptions = computed(() =>
    (form.workflow?.nodes ?? []).map((node) => ({
      label: `${node.name}（${node.nodeId}）`,
      value: node.nodeId,
    })),
  );

  const selectedNode = computed(() => {
    const nodes = form.workflow?.nodes ?? [];
    return nodes.find((node) => node.nodeId === selectedNodeId.value);
  });

  const variablesEntries = computed<WorkflowVariableEntry[]>(() => {
    const variables = form.workflow?.variables ?? {};
    return Object.entries(variables).map(([key, variable]) => ({
      key,
      type: variable?.type,
    }));
  });

  const descriptorOf = (type: string) => descriptorMap.value.get(type);

  function nextNodeId(dsl: AiWorkflowDsl, type: string) {
    const prefix = type.toLowerCase();
    let index = dsl.nodes.length + 1;
    let candidate = `${prefix}_${index}`;
    const existing = new Set(dsl.nodes.map((node) => node.nodeId));
    while (existing.has(candidate)) {
      index += 1;
      candidate = `${prefix}_${index}`;
    }
    return candidate;
  }

  function addNode(type: string) {
    const descriptor = descriptorOf(type);
    if (!descriptor) {
      return;
    }
    const dsl = ensureWorkflow();
    const nodeId = nextNodeId(dsl, type);
    const params: Record<string, unknown> = {};
    // LLM / Agent 节点默认沿用表单当前模型，减少一次必填遗漏
    if ((type === 'Llm' || type === 'Agent') && form.modelKey) {
      params.modelKey = form.modelKey;
    }
    dsl.nodes.push({
      nodeId,
      type,
      name: `${descriptor.displayName} ${dsl.nodes.length + 1}`,
      params,
    });
    selectedNodeId.value = nodeId;
  }

  function removeNode(nodeId: string) {
    const dsl = ensureWorkflow();
    dsl.nodes = dsl.nodes.filter((node) => node.nodeId !== nodeId);
    dsl.edges = dsl.edges.filter(
      (edge) => edge.from !== nodeId && edge.to !== nodeId,
    );
    if (selectedNodeId.value === nodeId) {
      selectedNodeId.value = '';
    }
  }

  function selectNode(nodeId: string) {
    selectedNodeId.value = nodeId;
  }

  function mutateNode(nodeId: string, patch: Partial<AiWorkflowNode>) {
    const dsl = ensureWorkflow();
    const node = dsl.nodes.find((item) => item.nodeId === nodeId);
    if (!node) {
      return;
    }
    Object.assign(node, patch);
  }

  function setNodeName(name: string) {
    if (selectedNodeId.value) {
      mutateNode(selectedNodeId.value, { name });
    }
  }

  function setNodeDisplayName(displayName: null | string) {
    if (selectedNodeId.value) {
      mutateNode(selectedNodeId.value, { displayName });
    }
  }

  function setNodeParams(
    nodeId: string,
    params: null | Record<string, unknown>,
  ) {
    mutateNode(nodeId, { params });
  }

  function addEdge(from: string, to: string, kind: AiEdgeKind) {
    if (!from || !to || from === to) {
      return false;
    }
    const dsl = ensureWorkflow();
    const duplicated = dsl.edges.some(
      (edge) => edge.from === from && edge.to === to && edge.kind === kind,
    );
    if (duplicated) {
      return false;
    }
    dsl.edges.push({ from, to, kind });
    return true;
  }

  function updateEdge(index: number, patch: Partial<AiWorkflowEdge>) {
    const dsl = ensureWorkflow();
    const edge = dsl.edges[index];
    if (!edge) {
      return;
    }
    const merged: AiWorkflowEdge = { ...edge };
    for (const [key, value] of Object.entries(patch)) {
      if (value !== undefined) {
        (merged as unknown as Record<string, unknown>)[key] = value;
      }
    }
    dsl.edges[index] = merged;
  }

  function removeEdge(index: number) {
    const dsl = ensureWorkflow();
    dsl.edges.splice(index, 1);
  }

  const edgeKindOptions = computed(() =>
    EDGE_KINDS.map((kind) => ({
      label: t(`pages.ai.agent.${EDGE_KIND_LABEL_KEYS[kind]}`),
      value: kind,
    })),
  );

  async function compile() {
    const dsl = ensureWorkflow();
    compiling.value = true;
    compileError.value = '';
    issues.value = [];
    lastResult.value = null;
    try {
      const result = await aiOrchestrationCompile(dsl);
      lastResult.value = result;
      issues.value = result?.issues ?? [];
      if (!result?.success) {
        window.message.warning(
          t('pages.ai.agent.compileFailedCount', {
            count: issues.value.length,
          }),
        );
      }
    } catch (error) {
      console.error(error);
      compileError.value = t('pages.ai.agent.compileError');
    } finally {
      compiling.value = false;
    }
  }

  return {
    categories,
    compileError,
    compiling,
    componentsLoadFailed,
    componentsReady,
    descriptorOf,
    edgeKindOptions,
    issues,
    lastResult,
    nodeOptions,
    selectNode,
    selectedNode,
    selectedNodeId,
    setNodeDisplayName,
    setNodeName,
    setNodeParams,
    addEdge,
    addNode,
    compile,
    loadComponents,
    removeEdge,
    removeNode,
    updateEdge,
    variablesEntries,
    workflow,
  };
}
