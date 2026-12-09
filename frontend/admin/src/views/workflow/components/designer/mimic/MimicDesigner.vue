<script setup lang="ts">
import type {
  DefJson,
  DesignerSaveBo,
  DesignerSaveFormBo,
  DesignerSaveVo,
  HandlerAuthVo,
  TreeVo,
} from '@/api/workflow/designer/model';
import type {
  WorkflowBusinessFormDescriptor,
  WorkflowFormDesign,
} from '@mud/contracts/workflow';
import type {
  ApprovalStep,
  Branch,
  FlowDocument,
  FlowIssue,
  FlowStep,
  InsertKind,
  Selection,
  WorkflowFieldDescriptor,
} from '@mud/workflow/core';

import type { FlowEditorContext } from './composables/use-flow-editor';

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
} from '@/api/workflow/definition';
import {
  handlerFeedback,
  queryDefById,
  saveDesignerJson,
} from '@/api/workflow/designer';
import { flowFormFields } from '@/api/workflow/form';
import { useVbenModal } from '@/components';
import { useAccess } from '@/components/access';
import { downloadByData } from '@/utils/file/download';
import { useI18n } from '@mud/ui/locales';
import {
  branchEndCode,
  clearStaleBusinessDescriptor,
  createNodeStep,
  findBusinessFormManifest,
  FlowParseError,
  mergeNodeEvents,
  newNodeCode,
  parseDefinition,
  parseStoredBusinessDescriptor,
  serializeDocument,
  toBusinessFormDescriptorInput,
  validateDocument,
} from '@mud/workflow/core';
import { FlowPreviewList, PreviewDetail } from '@mud/workflow/views';
import {
  emptyFormRule,
  extractFormFields,
  parseFormRule,
  stringifyFormRule,
} from '@mud/workflow/views/start';
import { useMediaQuery } from '@vueuse/core';
import { Alert, Button, Drawer, Modal, Spin } from 'antdv-next';

import HandlerSelectModal from '../handler/handler-select-modal.vue';
import ApplicantCard from './components/ApplicantCard.vue';
import DesignerHeader from './components/DesignerHeader.vue';
import EndCard from './components/EndCard.vue';
import FlowColumn from './components/FlowColumn.vue';
import FlowOutline from './components/FlowOutline.vue';
import FormDesignTab from './components/FormDesignTab.vue';
import ProblemDrawer from './components/ProblemDrawer.vue';
import ReleasePanel from './components/ReleasePanel.vue';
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
import ApplicantPanel from './panels/ApplicantPanel.vue';
import ApprovalNodePanel from './panels/ApprovalNodePanel.vue';
import BranchPanel from './panels/BranchPanel.vue';
import FlowAdvancedPanel from './panels/FlowAdvancedPanel.vue';
import FlowPropertiesPanel from './panels/FlowPropertiesPanel.vue';
import NodeKindPanel from './panels/NodeKindPanel.vue';

defineOptions({ name: 'MimicDesigner' });

const props = withDefaults(
  defineProps<{
    definitionId?: null | string;
    disabled?: boolean;
  }>(),
  {
    definitionId: null,
    disabled: false,
  },
);

const emit = defineEmits<{
  close: [];
  openVersion: [id: string];
  saved: [payload: { id: null | string }];
}>();

type DesignerTab = 'basic' | 'flow' | 'form' | 'release';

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

const { t } = useI18n() as unknown as {
  t: (key: string, args?: Record<string, unknown>) => string;
};

const { hasAccessByCodes } = useAccess();
const canPublish = computed(() =>
  hasAccessByCodes(['workflow:definition:publish']),
);
const canCopy = computed(() => hasAccessByCodes(['workflow:definition:copy']));
const canEditForm = computed(() => hasAccessByCodes(['workflow:form:edit']));
const canPublishForm = computed(() =>
  hasAccessByCodes(['workflow:form:publish']),
);

const loading = ref(true);
const saving = ref(false);
const loadError = ref('');
const saveError = ref('');
/** 打开设计器时的原始定义（保存兜底合并事件字段用，见 mergeNodeEvents） */
const originalDef = ref<DefJson | null>(null);
const categoryList = ref<TreeVo[]>([]);
const formPathList = ref<TreeVo[]>([]);
const nameMap = ref<Record<string, string>>({});
const fieldDescriptors = ref<readonly WorkflowFieldDescriptor[] | undefined>(
  undefined,
);
const fieldCatalogError = ref('');
const fieldCatalogLoading = ref(false);
let fieldDescriptorsRequest = 0;
const panelOpen = ref(false);
const problemOpen = ref(false);
/** 缺描述符保存软拦截引导卡（三动作） */
const descriptorGuideOpen = ref(false);
const previewOpen = ref(false);
const activeTab = ref<DesignerTab>('flow');
const outlineCollapsed = ref(false);
const desktopPanel = ref<null | { validate?: () => Promise<boolean> }>(null);
const mobilePanel = ref<null | { validate?: () => Promise<boolean> }>(null);
const formDesignTab = ref<null | { validate: () => string[] }>(null);
const releasePanel = ref<null | { autoValidate: () => void }>(null);
const formSchemaBaseline = ref('');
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
/** 已恢复本地草稿的时间戳（毫秒）；非空时顶部展示提示条，保存/发布/手动清除后关闭 */
const restoredDraftAt = ref<null | number>(null);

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
  () => props.disabled || !document.value.canEdit || loadFailed.value,
);

const businessRouteRegistered = computed(() => {
  const binding = document.value.formBinding;
  if (binding?.kind !== 'BUSINESS') return undefined;
  return Boolean(findBusinessFormManifest(binding.route));
});
const documentIssues = computed(() =>
  validateDocument(document.value, {
    fieldDescriptors: fieldDescriptors.value,
    routeRegistered: businessRouteRegistered.value,
  }),
);
/** ONLINE 未选精确版本只提示不阻断（D9：不再当作硬错误） */
const onlineVersionWarning = computed<FlowIssue | null>(() => {
  const binding = document.value.formBinding;
  if (binding?.kind !== 'ONLINE' || !binding.formId || binding.formVersionId) {
    return null;
  }
  return {
    level: 'warning',
    message: t('pages.workflow.mimic.designer.needOnlineVersion'),
    field: 'formBinding',
    anchor: 'basic',
  };
});
const issues = computed<FlowIssue[]>(() => {
  const extra = onlineVersionWarning.value;
  return extra ? [...documentIssues.value, extra] : documentIssues.value;
});
const errorIssues = computed(() =>
  issues.value.filter((issue) => issue.level === 'error'),
);
const warningIssues = computed(() =>
  issues.value.filter((issue) => issue.level === 'warning'),
);
/** 唯一允许触发保存软拦截 + 引导卡的级别（当前仅「缺描述符」） */
const blockingWarning = computed<FlowIssue | undefined>(() =>
  issues.value.find(
    (issue) => issue.level === 'warning' && issue.blocking === true,
  ),
);
/** 顶部全局 error 横幅：校验错误优先，其次字段目录装载失败（I5 唯一化） */
const errorBannerText = computed(
  () => errorIssues.value[0]?.message || fieldCatalogError.value,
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
    clone.name = t('pages.workflow.mimic.designer.duplicateSuffix', {
      name: clone.name || t('pages.workflow.mimic.nodeKinds.approval'),
    });
    delete clone.rejectTo;
    return clone;
  }
  clone.id = newNodeCode();
  clone.startCode = clone.id;
  clone.endCode = `gw_${clone.id}_end`;
  clone.branches = clone.branches.map((branch, index) => ({
    ...branch,
    id: `branch_${Math.random().toString(36).slice(2, 8)}`,
    name:
      branch.name ||
      t('pages.workflow.mimic.designer.branchName', {
        index: index + 1,
      }),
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
    notify(t('pages.workflow.mimic.designer.codeExists', { code: newCode }));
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
      if (step.decision)
        branch.name = t('pages.workflow.mimic.designer.ruleName', {
          index: insertAt + 1,
        });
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

function addDefaultBranch(stepId: string) {
  if (disabled.value) return;
  let newBranchId = '';
  let newBranchIndex = 0;
  commit((draft) => {
    const step = findStep(draft.steps, stepId);
    if (
      !step ||
      step.kind !== 'branch' ||
      step.gateway !== 'serial' ||
      step.decision ||
      step.branches.some(isDefaultBranch)
    ) {
      return;
    }
    const branch = createBranch('serial', step.branches.length);
    branch.name = t('pages.workflow.mimic.designer.elseBranchName');
    branch.condition = '';
    step.branches.push(branch);
    newBranchId = branch.id;
    newBranchIndex = step.branches.length - 1;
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
    notify(t('pages.workflow.mimic.designer.branchDegraded'));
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
  addDefaultBranch,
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
  fieldDescriptors,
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
    if (!props.definitionId) {
      throw new Error(t('pages.workflow.mimic.designer.missingId'));
    }
    const def = await queryDefById(props.definitionId);
    originalDef.value = def;
    categoryList.value = def.categoryList ?? [];
    formPathList.value = def.formPathList ?? [];
    const doc = parseDefinition(def);
    load(doc);
    formSchemaBaseline.value = currentFormSchemaText();
    await refreshNameMap();
    initDraft();
  } catch (error) {
    loadError.value =
      error instanceof FlowParseError
        ? error.message
        : t('pages.workflow.mimic.designer.loadFailed');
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
      title: t('pages.workflow.mimic.designer.restoreDraftTitle'),
      content: t('pages.workflow.mimic.designer.restoreDraftContent', {
        time: formatTime(draft.savedAt),
      }),
      okText: t('pages.workflow.mimic.designer.restore'),
      cancelText: t('pages.workflow.mimic.designer.discard'),
      onOk: () => {
        try {
          load(JSON.parse(draft.snapshot) as FlowDocument, {
            markSaved: false,
          });
          restoredDraftAt.value = draft.savedAt;
        } catch {
          notify(t('pages.workflow.mimic.designer.draftCorrupted'));
          clearDraft(key);
        }
      },
      onCancel: () => clearDraft(key),
    });
  }
  draftReady.value = true;
}

function parseDesignSchema(value: WorkflowFormDesign['schema']) {
  return parseFormRule(
    value && typeof value === 'object' ? JSON.stringify(value) : value,
  );
}

function currentFormSchemaText(): string {
  const schema = document.value.formDesign?.schema;
  if (!schema) return '';
  try {
    return stringifyFormRule(parseDesignSchema(schema));
  } catch {
    return typeof schema === 'string' ? schema : JSON.stringify(schema);
  }
}

function businessFormDescriptor(): undefined | WorkflowBusinessFormDescriptor {
  const value = document.value.startExt?.BusinessFormDescriptor;
  if (!value) return undefined;
  try {
    return (
      typeof value === 'string' ? JSON.parse(value) : value
    ) as WorkflowBusinessFormDescriptor;
  } catch {
    return undefined;
  }
}

watch(
  [
    () => document.value.formBinding,
    () => document.value.formDesign?.schema,
    () => document.value.startExt?.BusinessFormDescriptor,
  ],
  async () => {
    const request = ++fieldDescriptorsRequest;
    fieldDescriptors.value = undefined;
    fieldCatalogError.value = '';
    fieldCatalogLoading.value = false;
    const binding = document.value.formBinding;
    try {
      if (binding?.kind === 'ONLINE') {
        const design = document.value.formDesign;
        if (design?.schema) {
          fieldDescriptors.value = extractFormFields(
            parseDesignSchema(design.schema),
          );
          return;
        }
        if (!binding.formId) {
          fieldDescriptors.value = [];
          return;
        }
        if (!binding.formVersionId) {
          // 非 blocking：仅降级字段目录，由 onlineVersionWarning 提示补选精确版本（D9）。
          fieldDescriptors.value = [];
          return;
        }
        fieldCatalogLoading.value = true;
        const fields = await flowFormFields(
          binding.formId,
          binding.formVersionId,
        );
        if (request !== fieldDescriptorsRequest) return;
        fieldDescriptors.value = fields ?? [];
      } else if (binding?.kind === 'BUSINESS') {
        // 描述符非法时由文档校验报错并阻断保存；字段目录降级为空，不再抛错死锁（D1）。
        const parsed = parseStoredBusinessDescriptor(
          document.value.startExt?.BusinessFormDescriptor,
          binding.route,
        );
        fieldDescriptors.value = parsed.descriptor?.fields ?? [];
      }
    } catch (error) {
      if (request !== fieldDescriptorsRequest) return;
      fieldCatalogError.value =
        error instanceof Error
          ? error.message
          : t('pages.workflow.mimic.designer.fieldCatalogLoadFailed');
    } finally {
      if (request === fieldDescriptorsRequest) {
        fieldCatalogLoading.value = false;
      }
    }
  },
  { immediate: true },
);

/**
 * 模式切换 / 撤销 / 草稿恢复后的残留清理（I2/I3）：
 * formBinding 不再是 BUSINESS 而 startExt 仍带描述符时直接修正当前态；
 * 不产生历史记录，避免污染撤销栈。
 */
watch(
  () => document.value.formBinding?.kind,
  (kind) => {
    if (kind === 'BUSINESS') return;
    clearStaleBusinessDescriptor(document.value);
  },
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

function buildFormPayload(): DesignerSaveFormBo {
  const binding = document.value.formBinding;
  if (!binding || binding.kind === 'NONE') return { mode: 'none' };
  if (binding.kind === 'BUSINESS') {
    // 保存载荷使用编辑态输入（无 route），route 由后端按绑定注入。
    const descriptor = businessFormDescriptor();
    return {
      mode: 'business',
      route: binding.route,
      descriptor: descriptor
        ? toBusinessFormDescriptorInput(descriptor)
        : undefined,
    };
  }
  const design = document.value.formDesign;
  const schema = currentFormSchemaText();
  if (!binding.formId) {
    return {
      mode: 'online',
      schema: schema || stringifyFormRule(emptyFormRule()),
      formCode: design?.formCode,
      formName: design?.formName,
      categoryId: design?.categoryId,
    };
  }
  return {
    mode: 'online',
    formId: binding.formId,
    formVersionId: binding.formVersionId || undefined,
    schema: schema && schema !== formSchemaBaseline.value ? schema : undefined,
    expectedFormContentHash: design?.formContentHash || undefined,
  };
}

/**
 * 保存/预检载荷的唯一构建口径（handleSave、applySaveResult、发布页签共用）。
 * 编辑态的表单绑定可能不完整（刚切到在线表单、只选了表单未带出精确版本），
 * 此时 serializeDocument 会抛 FlowParseError；渲染期调用方必须容错，不得把异常抛进 render。
 */
function buildDesignerPayload(): DesignerSaveBo {
  return {
    expectedRevision: document.value.designRevision,
    definition: mergeNodeEvents(
      originalDef.value,
      serializeDocument(document.value),
    ),
    form: buildFormPayload(),
  };
}

/**
 * 渲染期安全的 payload：序列化失败时降级为 null 并携带原因，
 * 避免「发布设置」页签常驻求值把异常抛进渲染函数导致整个设计器 body 中断。
 */
const designerPayloadState = computed<{
  error: string;
  payload: DesignerSaveBo | null;
}>(() => {
  try {
    return { error: '', payload: buildDesignerPayload() };
  } catch (error) {
    return {
      error: error instanceof Error ? error.message : String(error),
      payload: null,
    };
  }
});
const designerPayload = computed(() => designerPayloadState.value.payload);
const payloadError = computed(() => designerPayloadState.value.error);

function applySaveResult(result: DesignerSaveVo) {
  const schema = currentFormSchemaText();
  document.value.id = result.definitionId;
  document.value.designRevision = result.revision;
  document.value.formBinding = result.formBinding;
  if (result.formBinding?.kind === 'ONLINE') {
    document.value.formDesign = {
      version: document.value.formDesign?.version ?? 0,
      status: document.value.formDesign?.status ?? 0,
      formId: result.formBinding.formId,
      formVersionId: result.formVersionId ?? result.formBinding.formVersionId,
      schema: schema || document.value.formDesign?.schema,
      formContentHash: result.formContentHash,
    };
  } else {
    document.value.formDesign = undefined;
  }
  formSchemaBaseline.value = schema;
  // 保存成功后定义必然可序列化；兜底重算防止任何边界时序拿到 null。
  const savedDefinition =
    designerPayloadState.value.payload?.definition ??
    mergeNodeEvents(originalDef.value, serializeDocument(document.value));
  originalDef.value = {
    ...savedDefinition,
    id: result.definitionId,
    designRevision: result.revision,
    formBinding: result.formBinding,
    formDesign: document.value.formDesign,
  };
  markSaved();
}

async function handleSave(): Promise<boolean> {
  if (disabled.value || loading.value) return false;
  if (fieldCatalogLoading.value) {
    notify(t('pages.workflow.mimic.designer.fieldCatalogLoadingSave'));
    return false;
  }
  const formErrors = formDesignTab.value?.validate() ?? [];
  if (formErrors.length > 0) {
    notify(formErrors[0]!);
    activeTab.value = 'form';
    return false;
  }
  const panel =
    isDesktop.value && activeTab.value === 'flow'
      ? desktopPanel.value
      : panelOpen.value
        ? mobilePanel.value
        : null;
  if (panel?.validate && !(await panel.validate())) {
    notify(t('pages.workflow.mimic.designer.fixPanelIssues'));
    return false;
  }
  if (errorIssues.value.length > 0) {
    problemOpen.value = true;
    notify(
      t('pages.workflow.mimic.designer.unfixedIssues', {
        count: errorIssues.value.length,
      }),
    );
    return false;
  }
  // blocking warning：不硬报错误，弹三动作引导（去配置/改用在线/改为无表单）
  if (blockingWarning.value) {
    descriptorGuideOpen.value = true;
    return false;
  }
  const payload = buildFormPayload();
  if (payload.schema && !canEditForm.value) {
    notify(t('pages.workflow.mimic.designer.noFormEditPermission'));
    return false;
  }
  saving.value = true;
  saveError.value = '';
  try {
    const result = await saveDesignerJson(buildDesignerPayload());
    applySaveResult(result);
    if (activeDraftKey.value) clearDraft(activeDraftKey.value);
    restoredDraftAt.value = null;
    emit('saved', { id: currentId.value ?? null });
    notify(
      t('pages.workflow.mimic.designer.saveSuccess', {
        revision: result.revision,
      }),
    );
    return true;
  } catch (error) {
    saveError.value =
      error instanceof Error
        ? error.message
        : t('pages.workflow.mimic.designer.saveFailed');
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
    title: t('pages.workflow.mimic.designer.simulateTitle'),
    content: t('pages.workflow.mimic.designer.simulateContent'),
    okText: t('pages.workflow.mimic.designer.saveAndSimulate'),
    cancelText: t('pages.common.cancel'),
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
    notify(t('pages.workflow.mimic.designer.historyLoadFailed'));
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
        ? t('pages.workflow.mimic.designer.historyParseFailed', {
            message: error.message,
          })
        : t('pages.workflow.mimic.designer.historyLoadFailed'),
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
    notify(t('pages.workflow.mimic.designer.copyVersionFailed'));
  }
}

async function handlePublish() {
  if (disabled.value || !currentId.value) return;
  if (fieldCatalogLoading.value) {
    notify(t('pages.workflow.mimic.designer.fieldCatalogLoadingPublish'));
    return;
  }
  if (dirty.value) {
    const ok = await handleSave();
    if (!ok) return;
  }
  activeTab.value = 'release';
  // F2：进入发布设置后若未预检/预检过期，自动补一次预检，避免静默禁用。
  await nextTick();
  releasePanel.value?.autoValidate();
}

/** 清除本地草稿（仅删缓存，不影响当前编辑内容与已发布版本） */
function clearRestoredDraft() {
  if (activeDraftKey.value) clearDraft(activeDraftKey.value);
  restoredDraftAt.value = null;
}

async function handlePublished() {
  const id = currentId.value;
  if (!id) return;
  try {
    const def = await queryDefById(id);
    originalDef.value = def;
    const doc = parseDefinition(def);
    load(doc);
    formSchemaBaseline.value = currentFormSchemaText();
    if (activeDraftKey.value) clearDraft(activeDraftKey.value);
    restoredDraftAt.value = null;
    await refreshNameMap();
  } catch {
    notify(t('pages.workflow.mimic.designer.publishedRefreshFailed'));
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

function openDescriptorGuide() {
  descriptorGuideOpen.value = false;
  activeTab.value = 'form';
}

/** 引导卡「改用在线表单」：切到 ONLINE（未选表单），残留描述符一并清理 */
function switchToOnlineForm() {
  commit(
    (draft) => {
      draft.formBinding = { kind: 'ONLINE', formId: '', formVersionId: '' };
      draft.formDesign = undefined;
      clearStaleBusinessDescriptor(draft);
    },
    { historyKey: 'flow.formBinding.switchOnline' },
  );
  descriptorGuideOpen.value = false;
}

/** 引导卡「改为无表单」：二次确认后清空绑定与描述符 */
function confirmSwitchToNoForm() {
  Modal.confirm({
    title: t('pages.workflow.mimic.designer.switchNoneConfirm.title'),
    content: t('pages.workflow.mimic.designer.switchNoneConfirm.content'),
    okText: t('pages.workflow.mimic.designer.switchNone'),
    cancelText: t('pages.common.cancel'),
    onOk: () => {
      commit(
        (draft) => {
          draft.formBinding = null;
          clearStaleBusinessDescriptor(draft);
        },
        { historyKey: 'flow.formBinding.switchNone' },
      );
      descriptorGuideOpen.value = false;
    },
  });
}

function handleLocate(issue: FlowIssue) {
  if (issue.anchor === 'basic') {
    activeTab.value = 'basic';
    problemOpen.value = false;
    return;
  }
  if (issue.anchor === 'form') {
    activeTab.value = 'form';
    problemOpen.value = false;
    return;
  }
  if (issue.anchor === 'release') {
    activeTab.value = 'release';
    problemOpen.value = false;
    return;
  }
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
  if (!isDesktop.value && issue.stepId) panelOpen.value = true;
  scrollToStep(issue.stepId ?? '');
}

function problemsRevalidate() {
  notify(
    t('pages.workflow.mimic.designer.revalidated', {
      errors: errorIssues.value.length,
      warnings: warningIssues.value.length,
    }),
  );
}

function handlePanelDone() {
  if (isDesktop.value) {
    notify(t('pages.workflow.mimic.designer.autoSaved'));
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
    notify(t('pages.workflow.mimic.designer.copyNeedSelect'));
    return;
  }
  const step = findStep(document.value.steps, current.id);
  if (!step) return;
  clipboard.value = JSON.parse(JSON.stringify(step)) as FlowStep;
  notify(t('pages.workflow.mimic.designer.copied'));
}

function pasteClipboard() {
  if (disabled.value) return;
  const source = clipboard.value;
  if (!source) {
    notify(t('pages.workflow.mimic.designer.clipboardEmpty'));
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
    notify(t('pages.workflow.mimic.designer.duplicateNeedApproval'));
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
  ++fieldDescriptorsRequest;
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
      :can-edit="document.canEdit"
      :can-publish="canPublish"
      :can-redo="canRedo"
      :can-undo="canUndo"
      :current-id="currentId"
      :dirty="dirty"
      :disabled="disabled"
      :definition-status="document.definitionStatus"
      :flow-code="document.flowCode"
      :is-publish="document.isPublish"
      :issues="issues"
      :last-saved-at="lastSavedAt"
      :mobile="isMobile"
      :outline-collapsed="outlineCollapsed"
      :revision="document.designRevision"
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
      v-if="errorBannerText"
      class="mx-3 mt-3"
      type="error"
      show-icon
      :message="errorBannerText"
    />
    <Alert
      v-if="!errorBannerText && blockingWarning"
      class="mx-3 mt-3"
      type="warning"
      show-icon
      :description="blockingWarning.message"
    >
      <div class="flex flex-wrap gap-2">
        <Button size="small" type="primary" @click="openDescriptorGuide">
          {{ $t('pages.workflow.mimic.designer.gotoDescriptor') }}
        </Button>
        <Button size="small" @click="switchToOnlineForm">
          {{ $t('pages.workflow.mimic.designer.switchOnline') }}
        </Button>
        <Button size="small" @click="confirmSwitchToNoForm">
          {{ $t('pages.workflow.mimic.designer.switchNone') }}
        </Button>
      </div>
    </Alert>
    <Alert
      v-if="saveError"
      class="mx-3 mt-3"
      type="error"
      show-icon
      closable
      :message="saveError"
      @close="saveError = ''"
    />
    <Alert
      v-if="restoredDraftAt"
      class="mx-3 mt-3"
      type="info"
      show-icon
      :message="
        $t('pages.workflow.mimic.designer.restoredDraftNotice', {
          time: formatTime(restoredDraftAt),
        })
      "
    >
      <div class="mt-1">
        <Button size="small" @click="clearRestoredDraft">
          {{ $t('pages.workflow.mimic.designer.clearDraft') }}
        </Button>
      </div>
    </Alert>

    <div class="relative min-h-0 flex-1 overflow-hidden">
      <Spin :spinning="loading" class="designer-body-spin h-full w-full">
        <div class="flex h-full min-h-0 flex-col">
          <Alert
            v-if="disabled && !loadFailed"
            class="mx-3 mt-2"
            type="info"
            show-icon
            :message="$t('pages.workflow.mimic.designer.readonly')"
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
              <div class="border-border mt-6 border-t pt-6">
                <FlowAdvancedPanel />
              </div>
            </div>
          </div>

          <div
            v-show="activeTab === 'form'"
            class="min-h-0 flex-1 overflow-y-auto"
          >
            <FormDesignTab
              ref="formDesignTab"
              :disabled="disabled || saving"
              @baseline="formSchemaBaseline = $event"
            />
          </div>

          <div
            v-show="activeTab === 'release'"
            class="min-h-0 flex-1 overflow-y-auto"
          >
            <ReleasePanel
              ref="releasePanel"
              :can-publish="canPublish"
              :can-publish-form="canPublishForm"
              :dirty="dirty"
              :disabled="disabled || loading"
              :issues="issues"
              :payload="designerPayload"
              :payload-error="payloadError"
              @published="handlePublished"
              @save="handleSave"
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
      :title="$t('pages.workflow.mimic.designer.propertyPanel')"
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

    <Modal
      v-model:open="descriptorGuideOpen"
      :title="$t('pages.workflow.mimic.designer.descriptorGuide.title')"
      :width="420"
      :footer="null"
    >
      <p class="text-muted-foreground text-sm">
        {{ $t('pages.workflow.mimic.designer.descriptorGuide.content') }}
      </p>
      <div class="mt-4 flex flex-wrap justify-end gap-2">
        <Button @click="descriptorGuideOpen = false">
          {{ $t('pages.common.cancel') }}
        </Button>
        <Button @click="confirmSwitchToNoForm">
          {{ $t('pages.workflow.mimic.designer.switchNone') }}
        </Button>
        <Button @click="switchToOnlineForm">
          {{ $t('pages.workflow.mimic.designer.switchOnline') }}
        </Button>
        <Button type="primary" @click="openDescriptorGuide">
          {{ $t('pages.workflow.mimic.designer.gotoDescriptor') }}
        </Button>
      </div>
    </Modal>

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

    <Drawer
      :open="previewOpen"
      placement="right"
      width="100%"
      :title="$t('pages.workflow.mimic.designer.flowPreview')"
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
