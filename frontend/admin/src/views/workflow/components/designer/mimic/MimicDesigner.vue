<script setup lang="ts">
import type {
  DefJson,
  HandlerAuthVo,
  TreeVo,
} from '@/api/workflow/designer/model';

import type { FlowEditorContext } from './composables/use-flow-editor';
import type {
  ApprovalStep,
  Branch,
  FlowDocument,
  FlowIssue,
  FlowStep,
  InsertKind,
  Selection,
} from './model/types';

import {
  computed,
  nextTick,
  onBeforeUnmount,
  onMounted,
  provide,
  ref,
  watch,
} from 'vue';

import {
  getHisListByKey,
  workflowDefinitionCopy,
  workflowDefinitionPublish,
} from '@/api/workflow/definition';
import {
  handlerFeedback,
  queryDef,
  queryDefById,
  saveDesignerJson,
} from '@/api/workflow/designer';
import { flowFormFields } from '@/api/workflow/form';
import { useVbenModal } from '@/components';
import { useAccess } from '@/components/access';
import { downloadByData } from '@/utils/file/download';
import { useMediaQuery } from '@vueuse/core';
import { Alert, Drawer, Modal, Spin } from 'antdv-next';

import HandlerSelectModal from '../handler/handler-select-modal.vue';
import { mergeNodeEvents } from '../property/property-format';
import ApplicantCard from './components/ApplicantCard.vue';
import DesignerHeader from './components/DesignerHeader.vue';
import EndCard from './components/EndCard.vue';
import FlowColumn from './components/FlowColumn.vue';
import FlowOutline from './components/FlowOutline.vue';
import ProblemDrawer from './components/ProblemDrawer.vue';
import SimulateDrawer from './components/SimulateDrawer.vue';
import StepList from './components/StepList.vue';
import VersionDiffDrawer from './components/VersionDiffDrawer.vue';
import { useFlowDocument } from './composables/use-flow-document';
import {
  clearDraft,
  draftKey,
  readDraft,
  writeDraft,
} from './composables/use-flow-draft';
import {
  createBranch,
  createBranchStep,
  createDecisionBranchStep,
  findApprovalStep,
  findBranchParent,
  findParentSteps,
  findStep,
  FLOW_EDITOR_KEY,
  resolveSteps,
} from './composables/use-flow-editor';
import { useFlowSelection } from './composables/use-flow-selection';
import { useFlowShortcuts } from './composables/use-flow-shortcuts';
import { branchEndCode } from './model/layout';
import { FlowParseError, parseDefinition } from './model/parse';
import { serializeDocument } from './model/serialize';
import { createNodeStep, newNodeCode } from './model/types';
import { validateDocument } from './model/validate';
import ApplicantPanel from './panels/ApplicantPanel.vue';
import ApprovalNodePanel from './panels/ApprovalNodePanel.vue';
import BranchPanel from './panels/BranchPanel.vue';
import FlowAdvancedPanel from './panels/FlowAdvancedPanel.vue';
import FlowPropertiesPanel from './panels/FlowPropertiesPanel.vue';
import NodeKindPanel from './panels/NodeKindPanel.vue';
import FlowPreviewList from './preview/FlowPreviewList.vue';
import PreviewDetail from './preview/PreviewDetail.vue';

defineOptions({ name: 'MimicDesigner' });

const props = withDefaults(
  defineProps<{
    definitionId?: null | string;
    disabled?: boolean;
    initial?: MimicInitial;
  }>(),
  {
    definitionId: null,
    disabled: false,
    initial: () => ({}),
  },
);

const emit = defineEmits<{
  close: [];
  openVersion: [id: string];
  saved: [payload: { id: null | string }];
}>();

interface MimicInitial {
  category?: string;
  flowCode?: string;
  flowName?: string;
  formPath?: string;
}

type DesignerTab = 'advanced' | 'basic' | 'flow';

const {
  canRedo,
  canUndo,
  commit,
  dirty,
  document,
  lastSavedAt,
  load,
  markSaved,
  redo,
  snapshot,
  undo,
} = useFlowDocument();
const { selection, select } = useFlowSelection();

const { hasAccessByCodes } = useAccess();
const canPublish = computed(() =>
  hasAccessByCodes(['workflow:definition:publish']),
);
const canCopy = computed(() => hasAccessByCodes(['workflow:definition:copy']));

const loading = ref(true);
const saving = ref(false);
const publishing = ref(false);
const loadError = ref('');
const saveError = ref('');
/** 打开设计器时的原始定义（保存兜底合并事件字段用，见 mergeNodeEvents） */
const originalDef = ref<DefJson | null>(null);
const categoryList = ref<TreeVo[]>([]);
const formPathList = ref<TreeVo[]>([]);
const nameMap = ref<Record<string, string>>({});
const decisionFields = ref<readonly string[] | undefined>(undefined);
let decisionFieldsRequest = 0;
const panelOpen = ref(false);
const problemOpen = ref(false);
const previewOpen = ref(false);
const publishOpen = ref(false);
const activeTab = ref<DesignerTab>('flow');
const outlineCollapsed = ref(false);
const desktopPanel = ref<null | { validate?: () => Promise<boolean> }>(null);
const mobilePanel = ref<null | { validate?: () => Promise<boolean> }>(null);
const previewDocument = ref<FlowDocument | null>(null);
const previewStepId = ref<null | string>(null);
const previewStatusText = ref('');
const simulateOpen = ref(false);
const versionCompareOpen = ref(false);
const diffBase = ref<FlowDocument | null>(null);
const diffTarget = ref<FlowDocument | null>(null);
const diffLabel = ref('');
const clipboard = ref<FlowStep | null>(null);
const pickerNodeId = ref('');
const draftReady = ref(false);
const activeDraftKey = ref('');

const isDesktop = useMediaQuery('(min-width: 1280px)');
const isMobile = useMediaQuery('(max-width: 767px)');

const [HandlerPicker, handlerPickerApi] = useVbenModal({
  connectedComponent: HandlerSelectModal,
});

/**
 * 定义解析失败时必须整体禁用编辑/保存：此时 document 不是后端定义的真实内容，
 * 保存会把画布内容写成一条新定义（id 丢失），破坏原定义与表单绑定。
 */
const loadFailed = computed(() => Boolean(loadError.value));
const disabled = computed(
  () => props.disabled || document.value.isPublish === 1 || loadFailed.value,
);

const issues = computed(() =>
  validateDocument(document.value, { decisionFields: decisionFields.value }),
);
const errorIssues = computed(() =>
  issues.value.filter((issue) => issue.level === 'error'),
);
const warningIssues = computed(() =>
  issues.value.filter((issue) => issue.level === 'warning'),
);
const errorsByStep = computed(() => {
  const map = new Map<string, string[]>();
  for (const issue of issues.value) {
    if (!issue.stepId) continue;
    const list = map.get(issue.stepId) ?? [];
    list.push(issue.message);
    map.set(issue.stepId, list);
  }
  return map;
});

const currentId = computed(() => props.definitionId ?? document.value.id);

/** 顶层存在条件分支时放宽中栏，容纳横向泳道 */
const hasRootBranch = computed(() =>
  document.value.steps.some((step) => step.kind === 'branch'),
);

const titleName = computed({
  get: () => document.value.flowName,
  set: (value: string) =>
    commit(
      (draft) => {
        draft.flowName = value;
      },
      { historyKey: 'flow.flowName' },
    ),
});

const panelComponent = computed(() => {
  const current = selection.value;
  if (current.type === 'step') {
    const step = findApprovalStep(document.value.steps, current.id);
    return step && (step.nodeKind ?? 'approval') !== 'approval'
      ? NodeKindPanel
      : ApprovalNodePanel;
  }
  if (current.type === 'branch' || current.type === 'condition') {
    return BranchPanel;
  }
  if (current.type === 'applicant') return ApplicantPanel;
  return FlowPropertiesPanel;
});

const panelProps = computed(() =>
  selection.value.type === 'flow'
    ? {
        categoryList: categoryList.value,
        formPathList: formPathList.value,
      }
    : {},
);

const previewSource = computed(() => previewDocument.value ?? document.value);
const previewDetailStep = computed(() =>
  previewStepId.value
    ? findApprovalStep(previewSource.value.steps, previewStepId.value)
    : null,
);

function notify(message: string) {
  window.message.info(message);
}

function formatTime(value: Date | number): string {
  const date = typeof value === 'number' ? new Date(value) : value;
  const pad = (num: number) => String(num).padStart(2, '0');
  return `${pad(date.getHours())}:${pad(date.getMinutes())}:${pad(
    date.getSeconds(),
  )}`;
}

/** 雪花 ID 保持字符串精度；非数字历史标识退回自然顺序。 */
function compareVersionIds(left: string, right: string): number {
  if (/^\d+$/.test(left) && /^\d+$/.test(right)) {
    const a = BigInt(left);
    const b = BigInt(right);
    return a < b ? 1 : a > b ? -1 : 0;
  }
  return left.localeCompare(right, undefined, { numeric: true });
}

/** 收集全流程已使用的节点编码（含分支块） */
function collectCodes(steps: FlowStep[]): string[] {
  const codes: string[] = [];
  for (const step of steps) {
    codes.push(step.id);
    if (step.kind === 'branch') {
      for (const branch of step.branches) {
        codes.push(...collectCodes(branch.steps));
      }
    }
  }
  return codes;
}

function walkApprovals(steps: FlowStep[], fn: (step: ApprovalStep) => void) {
  for (const step of steps) {
    if (step.kind === 'approval') {
      fn(step);
      continue;
    }
    for (const branch of step.branches) walkApprovals(branch.steps, fn);
  }
}

/** 复制节点时重新生成节点/分支标识，避免编码冲突 */
function regenerateStep(source: FlowStep): FlowStep {
  const clone = JSON.parse(JSON.stringify(source)) as FlowStep;
  if (clone.kind === 'approval') {
    clone.id = newNodeCode();
    clone.name = `${clone.name || '审批人'} 副本`;
    delete clone.rejectTo;
    return clone;
  }
  clone.id = newNodeCode();
  clone.startCode = clone.id;
  clone.endCode = `gw_${clone.id}_end`;
  clone.branches = clone.branches.map((branch, index) => ({
    ...branch,
    id: `branch_${Math.random().toString(36).slice(2, 8)}`,
    name: branch.name || `分支${index + 1}`,
    steps: branch.steps.map(regenerateStep),
  }));
  return clone;
}

/**
 * 直接汇聚到结束节点的分支块只在整条链尾成立；链尾之后新增步骤时，
 * 把它改为经同类型汇聚网关继续流转，避免后续步骤无法接入。
 */
function normalizeContinuation(
  steps: FlowStep[],
  endCode: string,
  atTail = true,
): void {
  steps.forEach((step, index) => {
    if (step.kind !== 'branch') return;
    const tail = atTail && index === steps.length - 1;
    if (!tail && branchEndCode(step) === endCode) {
      step.endCode = `gw_${step.id}_end`;
    }
    const branchesAtTail = tail && branchEndCode(step) === endCode;
    for (const branch of step.branches) {
      normalizeContinuation(branch.steps, endCode, branchesAtTail);
    }
  });
}

function insert(parentId: string, index: number, kind: InsertKind) {
  if (disabled.value) return;
  const step: FlowStep =
    kind === 'decision'
      ? createDecisionBranchStep()
      : kind === 'serial' || kind === 'parallel' || kind === 'inclusive'
        ? createBranchStep(kind)
        : createNodeStep(kind);
  commit((draft) => {
    const list = resolveSteps(draft, parentId);
    if (!list) return;
    list.splice(Math.max(0, Math.min(index, list.length)), 0, step);
    normalizeContinuation(draft.steps, draft.endCode || 'end');
  });
  select(
    step.kind === 'approval'
      ? { type: 'step', id: step.id }
      : { type: 'branch', id: step.id },
  );
}

function remove(id: string) {
  if (disabled.value) return;
  commit((draft) => {
    const list = findParentSteps(draft.steps, id);
    if (!list) return;
    const index = list.findIndex((step) => step.id === id);
    if (index >= 0) list.splice(index, 1);
  });
  select({ type: 'flow' });
}

function duplicate(id: string) {
  if (disabled.value) return;
  commit((draft) => {
    const list = findParentSteps(draft.steps, id);
    if (!list) return;
    const index = list.findIndex((step) => step.id === id);
    if (index < 0) return;
    list.splice(index + 1, 0, regenerateStep(list[index]!));
    normalizeContinuation(draft.steps, draft.endCode || 'end');
  });
}

function move(parentId: string, from: number, to: number) {
  if (disabled.value) return;
  commit((draft) => {
    const list = resolveSteps(draft, parentId);
    if (!list) return;
    if (
      from < 0 ||
      to < 0 ||
      from >= list.length ||
      to >= list.length ||
      from === to
    ) {
      return;
    }
    const [step] = list.splice(from, 1);
    if (step) list.splice(to, 0, step);
    normalizeContinuation(draft.steps, draft.endCode || 'end');
  });
}

function rename(id: string, name: string) {
  if (disabled.value) return;
  commit(
    (draft) => {
      const step = findApprovalStep(draft.steps, id);
      if (step) step.name = name;
    },
    { historyKey: `rename.${id}` },
  );
}

function renameCode(oldCode: string, newCode: string) {
  if (disabled.value || oldCode === newCode) return;
  const exists = collectCodes(document.value.steps).includes(newCode);
  if (exists) {
    notify(`节点编码已存在：${newCode}`);
    return;
  }
  commit((draft) => {
    const step = findApprovalStep(draft.steps, oldCode);
    if (!step) return;
    step.id = newCode;
    walkApprovals(draft.steps, (item) => {
      if (item.rejectTo === oldCode) item.rejectTo = newCode;
    });
  });
  if (selection.value.type === 'step' && selection.value.id === oldCode) {
    select({ type: 'step', id: newCode });
  }
}

function updateApproval(id: string, patch: Partial<ApprovalStep>) {
  if (disabled.value) return;
  commit((draft) => {
    const step = findApprovalStep(draft.steps, id);
    if (step) Object.assign(step, patch);
  });
}

function updateApplicant(patch: Partial<typeof document.value.applicant>) {
  if (disabled.value) return;
  commit((draft) => {
    Object.assign(draft.applicant, patch);
  });
}

function addBranch(stepId: string) {
  if (disabled.value) return;
  let newBranchId = '';
  let newBranchIndex = 0;
  commit((draft) => {
    const step = findStep(draft.steps, stepId);
    if (!step || step.kind !== 'branch') return;
    const branch = createBranch(step.gateway, step.branches.length);
    if (step.gateway === 'serial') {
      // 新条件默认插在默认条件/else 之前，并给出待填条件，触发字段级校验
      branch.condition = 'eq@@|';
      const defaultIndex = step.branches.findIndex(
        (item) => item.condition !== undefined && !item.condition.trim(),
      );
      const insertAt = defaultIndex >= 0 ? defaultIndex : step.branches.length;
      if (step.decision) branch.name = `规则${insertAt + 1}`;
      step.branches.splice(insertAt, 0, branch);
      newBranchIndex = insertAt;
    } else {
      step.branches.push(branch);
      newBranchIndex = step.branches.length - 1;
    }
    newBranchId = branch.id;
  });
  if (newBranchId) {
    select({
      type: 'condition',
      branchId: newBranchId,
      branchIndex: newBranchIndex,
    });
  }
}

function isDefaultBranch(branch?: Branch): boolean {
  return Boolean(
    branch && branch.condition !== undefined && !branch.condition.trim(),
  );
}

function moveBranch(branchId: string, delta: number) {
  if (disabled.value) return;
  commit((draft) => {
    const row = findBranchParent(draft.steps, branchId);
    if (!row) return;
    const branch = row.host.branches[row.index];
    if (!branch || isDefaultBranch(branch)) return;
    const next = row.index + delta;
    if (next < 0 || next >= row.host.branches.length) return;
    if (isDefaultBranch(row.host.branches[next])) return;
    const [moved] = row.host.branches.splice(row.index, 1);
    if (moved) row.host.branches.splice(next, 0, moved);
  });
}

function removeCondition(branchId: string) {
  if (disabled.value) return;
  let degraded = false;
  commit((draft) => {
    const row = findBranchParent(draft.steps, branchId);
    if (!row) return;
    if (row.host.branches.length <= 2) {
      const remaining = row.host.branches.find(
        (branch) => branch.id !== branchId,
      );
      if (!remaining) return;
      const parentList = findParentSteps(draft.steps, row.host.id);
      if (!parentList) return;
      const index = parentList.indexOf(row.host);
      if (index < 0) return;
      parentList.splice(index, 1, ...remaining.steps);
      degraded = true;
      return;
    }
    row.host.branches.splice(row.index, 1);
  });
  if (degraded) {
    notify('分支已退化为顺序节点');
  }
  select({ type: 'flow' });
}

function updateBranch(branchId: string, patch: Partial<Branch>) {
  if (disabled.value) return;
  commit((draft) => {
    const row = findBranchParent(draft.steps, branchId);
    if (row) Object.assign(row.branch, patch);
  });
}

provide<FlowEditorContext>(FLOW_EDITOR_KEY, {
  addBranch,
  closePanel: () => {
    panelOpen.value = false;
  },
  commit,
  get disabled() {
    return disabled.value;
  },
  document,
  duplicate,
  errors: errorsByStep,
  insert,
  issues,
  move,
  moveBranch,
  nameMap,
  notify,
  openHandlerPicker,
  openPanel: () => {
    panelOpen.value = true;
  },
  remove,
  removeCondition,
  rename,
  renameCode,
  select,
  selection,
  updateApplicant,
  updateApproval,
  updateBranch,
});

async function refreshNameMap(source: FlowDocument = document.value) {
  const flags = new Set<string>();
  for (const flag of source.applicant.permissionFlag ?? []) {
    if (flag) flags.add(flag);
  }
  walkApprovals(source.steps, (step) => {
    for (const flag of step.permissionFlag ?? []) {
      if (flag) flags.add(flag);
    }
  });
  if (flags.size === 0) {
    nameMap.value = {};
    return;
  }
  try {
    const feedback = await handlerFeedback([...flags]);
    nameMap.value = Object.fromEntries(
      feedback
        .filter((item) => item.handlerName)
        .map((item) => [item.storageId, item.handlerName!]),
    );
  } catch {
    // 名称回显失败不影响编辑
  }
}

async function loadDocument() {
  loading.value = true;
  loadError.value = '';
  try {
    const def = props.definitionId
      ? await queryDefById(props.definitionId)
      : await queryDef();
    originalDef.value = def;
    categoryList.value = def.categoryList ?? [];
    formPathList.value = def.formPathList ?? [];
    const doc = parseDefinition(def);
    if (!props.definitionId) {
      if (props.initial.flowName) doc.flowName = props.initial.flowName;
      if (props.initial.flowCode) doc.flowCode = props.initial.flowCode;
      if (props.initial.category) doc.category = props.initial.category;
      if (props.initial.formPath) doc.formPath = props.initial.formPath;
    }
    load(doc);
    await refreshNameMap();
    initDraft();
  } catch (error) {
    loadError.value =
      error instanceof FlowParseError
        ? error.message
        : '流程定义加载失败，请返回列表重试';
  } finally {
    loading.value = false;
  }
}

function initDraft() {
  draftReady.value = false;
  if (disabled.value) {
    draftReady.value = true;
    return;
  }
  const key = draftKey(
    props.definitionId ?? document.value.id,
    document.value.flowCode,
  );
  activeDraftKey.value = key;
  const draft = readDraft(key);
  if (draft && draft.snapshot !== snapshot()) {
    Modal.confirm({
      title: '恢复本地草稿',
      content: `检测到 ${formatTime(draft.savedAt)} 的未保存修改，是否恢复？`,
      okText: '恢复',
      cancelText: '丢弃',
      onOk: () => {
        try {
          load(JSON.parse(draft.snapshot) as FlowDocument, {
            markSaved: false,
          });
        } catch {
          notify('草稿内容损坏，已放弃恢复');
          clearDraft(key);
        }
      },
      onCancel: () => clearDraft(key),
    });
  }
  draftReady.value = true;
}

/** 仅在线表单可读取真实字段目录；业务表单变量无法枚举时不启用目标存在性校验。 */
watch(
  [() => document.value.formCustom, () => document.value.formPath],
  async ([formCustom, formPath]) => {
    const request = ++decisionFieldsRequest;
    decisionFields.value = undefined;
    if (formCustom !== 'Y' || !formPath || !/^\d+$/.test(formPath)) return;
    try {
      const fields = await flowFormFields(formPath);
      if (request !== decisionFieldsRequest) return;
      decisionFields.value = (fields ?? [])
        .map((field) => field.path ?? field.field)
        .filter((field): field is string => Boolean(field));
    } catch {
      // 字段目录加载失败时不误拒业务表单中合法的流程变量。
    }
  },
  { immediate: true },
);

let draftTimer: ReturnType<typeof setTimeout> | undefined;

watch(
  document,
  () => {
    if (!draftReady.value || disabled.value || !activeDraftKey.value) return;
    if (draftTimer) clearTimeout(draftTimer);
    draftTimer = setTimeout(() => {
      writeDraft(activeDraftKey.value, snapshot());
    }, 1000);
  },
  { deep: true },
);

async function handleSave(): Promise<boolean> {
  if (disabled.value || loading.value) return false;
  const panel =
    isDesktop.value && activeTab.value === 'flow'
      ? desktopPanel.value
      : panelOpen.value
        ? mobilePanel.value
        : null;
  if (panel?.validate && !(await panel.validate())) {
    notify('请先修复属性面板中的校验问题');
    return false;
  }
  if (errorIssues.value.length > 0) {
    problemOpen.value = true;
    notify(`还有 ${errorIssues.value.length} 个问题未修复`);
    return false;
  }
  saving.value = true;
  saveError.value = '';
  try {
    const payload = mergeNodeEvents(
      originalDef.value,
      serializeDocument(document.value),
    );
    await saveDesignerJson(payload);
    originalDef.value = payload;
    markSaved();
    if (activeDraftKey.value) clearDraft(activeDraftKey.value);
    emit('saved', { id: currentId.value ?? null });
    notify('保存成功');
    return true;
  } catch (error) {
    saveError.value =
      error instanceof Error ? error.message : '保存失败，请稍后重试';
    return false;
  } finally {
    saving.value = false;
  }
}

function downloadJson() {
  const json = JSON.stringify(serializeDocument(document.value), null, 2);
  downloadByData(
    new Blob([json], { type: 'application/json' }),
    `${document.value.flowName || 'flow'}.json`,
  );
}

async function handleSimulate() {
  if (disabled.value || loading.value) return;
  if (currentId.value && !dirty.value) {
    simulateOpen.value = true;
    return;
  }
  Modal.confirm({
    title: '保存后模拟运行',
    content: '模拟使用后端已保存的流程版本。是否先保存当前修改，再开始模拟？',
    okText: '保存并模拟',
    cancelText: '取消',
    onOk: async () => {
      if (await handleSave()) simulateOpen.value = true;
    },
  });
}

async function openPreview() {
  previewDocument.value = null;
  previewStepId.value = null;
  previewStatusText.value = '';
  await refreshNameMap();
  previewOpen.value = true;
}

async function handleVersionSelect(id: string) {
  try {
    const def = await queryDefById(id);
    const historicalDocument = parseDefinition(def);
    await refreshNameMap(historicalDocument);
    previewDocument.value = historicalDocument;
    previewStepId.value = null;
    previewStatusText.value = def.version ? `V${def.version}` : '';
    previewOpen.value = true;
  } catch {
    notify('历史版本加载失败');
  }
}

async function handleVersionCompare(id: string) {
  try {
    const def = await queryDefById(id);
    diffBase.value = document.value;
    diffTarget.value = parseDefinition(def);
    diffLabel.value = def.version ? `V${def.version}` : `#${id}`;
    versionCompareOpen.value = true;
  } catch (error) {
    notify(
      error instanceof FlowParseError
        ? `历史版本解析失败：${error.message}`
        : '历史版本加载失败',
    );
  }
}

async function handleVersionCopy(id: string) {
  try {
    await workflowDefinitionCopy(id);
    const list = await getHisListByKey(document.value.flowCode);
    const candidates = list
      .filter((item) => String(item.id) !== String(currentId.value))
      .sort((a, b) => compareVersionIds(String(b.id), String(a.id)));
    const nextId = candidates[0]?.id ?? id;
    emit('openVersion', String(nextId));
  } catch {
    notify('复制版本失败');
  }
}

async function handlePublish() {
  if (disabled.value || !currentId.value) return;
  if (dirty.value) {
    const ok = await handleSave();
    if (!ok) return;
  }
  publishOpen.value = true;
}

async function confirmPublish() {
  const id = currentId.value;
  if (!id || errorIssues.value.length > 0) return;
  publishing.value = true;
  try {
    await workflowDefinitionPublish(id);
    load({ ...document.value, isPublish: 1 });
    publishOpen.value = false;
    notify('发布成功，流程已转为只读');
  } catch {
    notify('发布失败，请稍后重试');
  } finally {
    publishing.value = false;
  }
}

function selectionAnchorId(target: Selection): string {
  if (target.type === 'step' || target.type === 'branch') return target.id;
  if (target.type === 'condition') {
    const row = findBranchParent(document.value.steps, target.branchId);
    return row?.host.id ?? '';
  }
  return '';
}

function scrollToStep(id: string) {
  if (!id) return;
  void nextTick(() => {
    window.document
      .querySelector(`[data-step-id="${id}"]`)
      ?.scrollIntoView({ block: 'center', behavior: 'smooth' });
  });
}

function handleOutlineSelect(target: Selection) {
  select(target);
  scrollToStep(selectionAnchorId(target));
}

function handleLocate(issue: FlowIssue) {
  if (issue.branchId) {
    const row = findBranchParent(document.value.steps, issue.branchId);
    if (row) {
      select({
        type: 'condition',
        branchId: issue.branchId,
        branchIndex: row.index,
      });
    }
  } else if (issue.stepId) {
    const step = findStep(document.value.steps, issue.stepId);
    select(
      step?.kind === 'branch'
        ? { type: 'branch', id: issue.stepId }
        : { type: 'step', id: issue.stepId },
    );
  } else {
    select({ type: 'flow' });
  }
  problemOpen.value = false;
  publishOpen.value = false;
  if (!isDesktop.value && issue.stepId) panelOpen.value = true;
  scrollToStep(issue.stepId ?? '');
}

function handlePublishLocate(issue: FlowIssue) {
  publishOpen.value = false;
  handleLocate(issue);
}

function problemsRevalidate() {
  notify(
    `已重新校验：${errorIssues.value.length} 个错误，${warningIssues.value.length} 条提醒`,
  );
}

function handlePanelDone() {
  if (isDesktop.value) {
    notify('配置已即时保存');
    return;
  }
  panelOpen.value = false;
}

function openHandlerPicker(nodeId: string, tab?: string) {
  const step = findApprovalStep(document.value.steps, nodeId);
  if (!step || disabled.value) return;
  pickerNodeId.value = nodeId;
  handlerPickerApi.setData({
    selected: step.permissionFlag.filter(Boolean).map((flag) => ({
      handlerName: nameMap.value[flag] ?? flag,
      storageId: flag,
    })),
    tab,
  });
  handlerPickerApi.open();
}

function handlePickerFinish(rows: HandlerAuthVo[]) {
  const values = [
    ...new Set(
      rows
        .map((row) => row.storageId)
        .filter((value): value is string => Boolean(value)),
    ),
  ];
  updateApproval(pickerNodeId.value, { permissionFlag: values });
  void refreshNameMap();
}

function copySelected() {
  const current = selection.value;
  if (current.type !== 'step' && current.type !== 'branch') {
    notify('请选择节点后再复制');
    return;
  }
  const step = findStep(document.value.steps, current.id);
  if (!step) return;
  clipboard.value = JSON.parse(JSON.stringify(step)) as FlowStep;
  notify('已复制到剪贴板');
}

function pasteClipboard() {
  if (disabled.value) return;
  const source = clipboard.value;
  if (!source) {
    notify('剪贴板为空');
    return;
  }
  const current = selection.value;
  const pending: FlowStep[] = [];
  commit((draft) => {
    let list: FlowStep[] | null = null;
    let index = 0;
    if (current.type === 'step') {
      list = findParentSteps(draft.steps, current.id);
      if (list) {
        index = list.findIndex((item) => item.id === current.id) + 1;
      }
    } else if (current.type === 'condition') {
      const row = findBranchParent(draft.steps, current.branchId);
      if (row) {
        list = row.branch.steps;
        index = list.length;
      }
    }
    if (!list) {
      list = draft.steps;
      index = list.length;
    }
    const clone = regenerateStep(source);
    pending.push(clone);
    list.splice(index, 0, clone);
    normalizeContinuation(draft.steps, draft.endCode || 'end');
  });
  const inserted = pending[0];
  if (inserted) {
    select(
      inserted.kind === 'approval'
        ? { type: 'step', id: inserted.id }
        : { type: 'branch', id: inserted.id },
    );
  }
}

function duplicateSelected() {
  const current = selection.value;
  if (current.type !== 'step') {
    notify('请选择审批节点后再快速复制');
    return;
  }
  duplicate(current.id);
}

function removeSelected() {
  const current = selection.value;
  if (current.type === 'step' || current.type === 'branch') remove(current.id);
  else if (current.type === 'condition') removeCondition(current.branchId);
}

useFlowShortcuts({
  copy: copySelected,
  duplicate: duplicateSelected,
  paste: pasteClipboard,
  redo,
  remove: removeSelected,
  save: () => {
    void handleSave();
  },
  undo,
});

function handleKeydown(event: KeyboardEvent) {
  if (event.key !== 'Escape') return;
  if (panelOpen.value) {
    panelOpen.value = false;
    return;
  }
  if (problemOpen.value) {
    problemOpen.value = false;
    return;
  }
  if (previewOpen.value) previewOpen.value = false;
}

function handleBeforeUnload(event: BeforeUnloadEvent) {
  if (!dirty.value) return;
  event.preventDefault();
  event.returnValue = '';
}

onMounted(() => {
  window.addEventListener('keydown', handleKeydown);
  window.addEventListener('beforeunload', handleBeforeUnload);
  void loadDocument();
});

onBeforeUnmount(() => {
  window.removeEventListener('keydown', handleKeydown);
  window.removeEventListener('beforeunload', handleBeforeUnload);
  if (draftTimer) clearTimeout(draftTimer);
});
</script>

<template>
  <div class="bg-background flex h-full min-h-0 flex-col">
    <DesignerHeader
      v-model:active-tab="activeTab"
      v-model:name="titleName"
      :can-copy="canCopy"
      :can-publish="canPublish"
      :can-redo="canRedo"
      :can-undo="canUndo"
      :current-id="currentId"
      :dirty="dirty"
      :disabled="disabled"
      :flow-code="document.flowCode"
      :is-publish="document.isPublish"
      :issues="issues"
      :last-saved-at="lastSavedAt"
      :mobile="isMobile"
      :outline-collapsed="outlineCollapsed"
      :saving="saving"
      :show-outline="isDesktop && activeTab === 'flow'"
      @back="emit('close')"
      @download-json="downloadJson"
      @open-panel="panelOpen = true"
      @open-problems="problemOpen = true"
      @preview="openPreview"
      @publish="handlePublish"
      @redo="redo"
      @save="handleSave"
      @simulate="handleSimulate"
      @toggle-outline="outlineCollapsed = !outlineCollapsed"
      @undo="undo"
      @version-compare="handleVersionCompare"
      @version-copy="handleVersionCopy"
      @version-select="handleVersionSelect"
    />

    <Alert
      v-if="loadError"
      class="m-3"
      type="error"
      show-icon
      :message="loadError"
    />
    <Alert
      v-if="saveError"
      class="mx-3 mt-3"
      type="error"
      show-icon
      closable
      :message="saveError"
      @close="saveError = ''"
    />

    <div class="relative min-h-0 flex-1 overflow-hidden">
      <Spin :spinning="loading" class="designer-body-spin h-full w-full">
        <div class="flex h-full min-h-0 flex-col">
          <Alert
            v-if="disabled && !loadFailed"
            class="mx-3 mt-2"
            type="info"
            show-icon
            message="该流程已发布，当前为只读状态；如需修改请复制新版本。"
          />

          <div
            v-if="activeTab === 'flow'"
            class="flex min-h-0 flex-1 overflow-hidden"
          >
            <FlowOutline
              v-if="isDesktop && !outlineCollapsed"
              :document="document"
              :issues="issues"
              :selection="selection"
              @select="handleOutlineSelect"
            />
            <FlowColumn class="min-w-0" :wide="isDesktop && hasRootBranch">
              <ApplicantCard />
              <StepList parent-id="root" :steps="document.steps" />
              <EndCard />
            </FlowColumn>
            <aside
              v-if="isDesktop"
              class="bg-card border-border flex min-h-0 w-[360px] shrink-0 flex-col overflow-hidden border-l p-3"
            >
              <component
                ref="desktopPanel"
                :is="panelComponent"
                v-bind="panelProps"
                class="min-h-0 flex-1 overflow-y-auto"
                @done="handlePanelDone"
              />
            </aside>
          </div>

          <div
            v-else-if="activeTab === 'basic'"
            class="min-h-0 flex-1 overflow-y-auto"
          >
            <div class="mx-auto w-full max-w-[720px] px-4 py-6">
              <FlowPropertiesPanel
                :category-list="categoryList"
                :form-path-list="formPathList"
              />
            </div>
          </div>

          <div v-else class="min-h-0 flex-1 overflow-y-auto">
            <FlowAdvancedPanel
              :category-list="categoryList"
              :form-path-list="formPathList"
            />
          </div>
        </div>
      </Spin>
    </div>

    <Drawer
      :open="panelOpen"
      :placement="isMobile ? 'bottom' : 'right'"
      :height="isMobile ? '88%' : undefined"
      :width="isMobile ? undefined : 400"
      title="属性配置"
      @close="panelOpen = false"
    >
      <div class="flex h-full min-h-0 flex-col">
        <component
          ref="mobilePanel"
          :is="panelComponent"
          v-bind="panelProps"
          class="min-h-0 flex-1 overflow-y-auto"
          @done="handlePanelDone"
        />
      </div>
    </Drawer>

    <ProblemDrawer
      :issues="issues"
      :open="problemOpen"
      @close="problemOpen = false"
      @locate="handleLocate"
      @revalidate="problemsRevalidate"
    />

    <SimulateDrawer
      v-model:open="simulateOpen"
      :definition-id="currentId"
      :document="document"
    />

    <VersionDiffDrawer
      v-model:open="versionCompareOpen"
      :base="diffBase"
      :target="diffTarget"
      :target-label="diffLabel"
    />

    <Modal
      v-model:open="publishOpen"
      title="发布前检查"
      :confirm-loading="publishing"
      :ok-button-props="{ disabled: errorIssues.length > 0 }"
      ok-text="确认发布"
      cancel-text="取消"
      @ok="confirmPublish"
    >
      <div class="flex flex-col gap-3">
        <Alert
          v-if="errorIssues.length > 0"
          type="error"
          show-icon
          :message="`存在 ${errorIssues.length} 个阻断发布的错误`"
        />
        <div v-if="errorIssues.length > 0" class="flex flex-col gap-1">
          <button
            v-for="(issue, index) in errorIssues"
            :key="`publish-error-${index}`"
            type="button"
            class="hover:bg-muted/60 rounded px-2 py-1 text-left text-xs text-red-600"
            @click="handlePublishLocate(issue)"
          >
            {{ issue.message }}
          </button>
        </div>
        <Alert
          v-if="warningIssues.length > 0"
          type="warning"
          show-icon
          :message="`${warningIssues.length} 条提醒，确认后可继续发布`"
        />
        <div v-if="warningIssues.length > 0" class="flex flex-col gap-1">
          <button
            v-for="(issue, index) in warningIssues"
            :key="`publish-warning-${index}`"
            type="button"
            class="hover:bg-muted/60 rounded px-2 py-1 text-left text-xs text-amber-600"
            @click="handlePublishLocate(issue)"
          >
            {{ issue.message }}
          </button>
        </div>
        <p class="text-muted-foreground text-xs">
          发布后流程不可原地编辑；修改需复制新版本。确认发布？
        </p>
      </div>
    </Modal>

    <Drawer
      :open="previewOpen"
      placement="right"
      width="100%"
      title="流程预览"
      @close="previewOpen = false"
    >
      <div class="flex h-full min-h-0 flex-col">
        <div class="flex min-h-0 flex-1 gap-3">
          <div class="min-w-0 flex-1 overflow-y-auto">
            <FlowPreviewList
              fill
              selectable
              :document="previewSource"
              :selected-id="previewStepId"
              :status-text="previewStatusText"
              @select="(step: ApprovalStep) => (previewStepId = step.id)"
            />
          </div>
          <PreviewDetail
            class="border-border w-[320px] shrink-0 rounded-md border"
            :document="previewSource"
            :name-map="nameMap"
            :step="previewDetailStep"
          />
        </div>
      </div>
    </Drawer>

    <HandlerPicker @finish="handlePickerFinish" />
  </div>
</template>

<style scoped>
/*
 * Spin 的内容容器默认没有高度，会把内部的 h-full 链断成 auto，
 * 导致三列随内容一起撑高、由页面整体滚动。这里让容器填满 Spin 根节点，
 * 保证左大纲 / 中画布 / 右属性面板各自获得确定高度并独立滚动。
 */
:deep(.designer-body-spin > .ant-spin-container) {
  height: 100%;
  min-height: 0;
}
</style>
