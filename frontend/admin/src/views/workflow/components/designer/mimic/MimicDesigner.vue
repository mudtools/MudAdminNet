<script setup lang="ts">
import type { DefJson, TreeVo } from '@/api/workflow/designer/model';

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
  workflowDefinitionInfo,
} from '@/api/workflow/definition';
import {
  handlerFeedback,
  queryDef,
  queryDefById,
  saveDesignerJson,
} from '@/api/workflow/designer';
import { downloadByData } from '@/utils/file/download';
import {
  ArrowLeftOutlined,
  DownloadOutlined,
  ExclamationCircleOutlined,
  EyeOutlined,
  MoreOutlined,
  RedoOutlined,
  SaveOutlined,
  UndoOutlined,
} from '@antdv-next/icons';
import { useMediaQuery } from '@vueuse/core';
import {
  Alert,
  Button,
  Drawer,
  Input,
  Modal,
  Popover,
  Spin,
  Tag,
} from 'antdv-next';

import DesignerCapabilityDialog from '../designer-capability-dialog.vue';
import { mergeNodeEvents } from '../property/property-format';
import ApplicantCard from './components/ApplicantCard.vue';
import EndCard from './components/EndCard.vue';
import FlowColumn from './components/FlowColumn.vue';
import StepList from './components/StepList.vue';
import { useFlowDocument } from './composables/use-flow-document';
import {
  createApprovalStep,
  createBranch,
  createBranchStep,
  findApprovalStep,
  findBranchParent,
  findParentSteps,
  findStep,
  FLOW_EDITOR_KEY,
  resolveSteps,
} from './composables/use-flow-editor';
import { useFlowSelection } from './composables/use-flow-selection';
import { useFlowShortcuts } from './composables/use-flow-shortcuts';
import { branchEndCode, branchStartCode } from './model/layout';
import { FlowParseError, parseDefinition } from './model/parse';
import { serializeDocument } from './model/serialize';
import { gatewayLabel, permissionSummary } from './model/summary';
import { createEmptyDocument, newNodeCode } from './model/types';
import { validateDocument } from './model/validate';
import ApprovalNodePanel from './panels/ApprovalNodePanel.vue';
import BranchPanel from './panels/BranchPanel.vue';
import FlowPropertiesPanel from './panels/FlowPropertiesPanel.vue';
import FlowPreviewList from './preview/FlowPreviewList.vue';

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
  saved: [payload: { id: null | string }];
}>();

interface MimicInitial {
  category?: string;
  flowCode?: string;
  flowName?: string;
  formPath?: string;
}

const {
  canRedo,
  canUndo,
  commit,
  dirty,
  document,
  load,
  markSaved,
  redo,
  undo,
} = useFlowDocument();
const { selection, select } = useFlowSelection();

const loading = ref(true);
const saving = ref(false);
const loadError = ref('');
const saveError = ref('');
const rebuildDocument = ref<FlowDocument | null>(null);
/** 打开设计器时的原始定义（保存兜底合并事件字段用，见 mergeNodeEvents） */
const originalDef = ref<DefJson | null>(null);
const categoryList = ref<TreeVo[]>([]);
const formPathList = ref<TreeVo[]>([]);
const nameMap = ref<Record<string, string>>({});
const panelOpen = ref(false);
const previewOpen = ref(false);
const problemOpen = ref(false);

const isDesktop = useMediaQuery('(min-width: 1280px)');
const isMobile = useMediaQuery('(max-width: 767px)');

const disabled = computed(
  () => props.disabled || document.value.isPublish === 1,
);

const issues = computed(() => validateDocument(document.value));
const errorIssues = computed(() =>
  issues.value.filter((issue) => issue.level === 'error'),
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

const panelTitle = computed(() => {
  const current = selection.value;
  if (current.type === 'applicant') return '发起人';
  if (current.type === 'step') {
    const step = findStep(document.value.steps, current.id);
    return step?.kind === 'approval' ? step.name || '审批节点' : '审批节点';
  }
  if (current.type === 'branch') return '分支设置';
  if (current.type === 'condition') return '分支条件';
  return '流程属性';
});

const applicantName = computed({
  get: () => document.value.applicant.name,
  set: (value: string) =>
    commit(
      (draft) => {
        draft.applicant.name = value;
      },
      { historyKey: 'applicant.name' },
    ),
});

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

const applicantSummary = computed(() =>
  permissionSummary(document.value.applicant.permissionFlag, nameMap.value),
);

function notify(message: string) {
  window.message.info(message);
}

function insert(parentId: string, index: number, kind: InsertKind) {
  if (disabled.value) return;
  const step: FlowStep =
    kind === 'approval' ? createApprovalStep() : createBranchStep(kind);
  commit((draft) => {
    const list = resolveSteps(draft, parentId);
    if (!list) return;
    list.splice(Math.max(0, Math.min(index, list.length)), 0, step);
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

function moveBranch(branchId: string, delta: number) {
  if (disabled.value) return;
  commit((draft) => {
    const row = findBranchParent(draft.steps, branchId);
    if (!row) return;
    const next = row.index + delta;
    if (next < 0 || next >= row.host.branches.length) return;
    const [branch] = row.host.branches.splice(row.index, 1);
    if (branch) row.host.branches.splice(next, 0, branch);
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
  select({ type: 'flow' });
  if (degraded) notify('分支仅剩一条，已自动退化为普通步骤');
}

function updateBranch(branchId: string, patch: Partial<Branch>) {
  if (disabled.value) return;
  commit(
    (draft) => {
      const row = findBranchParent(draft.steps, branchId);
      if (row) Object.assign(row.branch, patch);
    },
    { historyKey: `branch.${branchId}` },
  );
}

const editorContext: FlowEditorContext = {
  addBranch,
  commit,
  get disabled() {
    return disabled.value;
  },
  document,
  duplicate,
  errors: errorsByStep,
  insert,
  move,
  moveBranch,
  nameMap,
  notify,
  remove,
  removeCondition,
  rename,
  renameCode,
  select,
  selection,
  updateApplicant,
  updateApproval,
  updateBranch,
};

provide(FLOW_EDITOR_KEY, editorContext);

watch(selection, () => {
  if (!isDesktop.value) panelOpen.value = true;
});

watch(
  document,
  () => {
    refreshNameMap();
  },
  { deep: true },
);

useFlowShortcuts({
  redo,
  remove: () => {
    if (selection.value.type === 'step') remove(selection.value.id);
    else if (selection.value.type === 'condition') {
      removeCondition(selection.value.branchId);
    }
  },
  save: () => handleSave(),
  undo,
});

let nameTimer: null | ReturnType<typeof setTimeout> = null;

function refreshNameMap() {
  if (nameTimer) clearTimeout(nameTimer);
  nameTimer = setTimeout(async () => {
    const flags = [...collectFlags(document.value.steps)];
    if (flags.length === 0) return;
    try {
      const feedback = await handlerFeedback(flags);
      const next = { ...nameMap.value };
      for (const item of feedback) {
        if (item.handlerName) next[item.storageId] = item.handlerName;
      }
      nameMap.value = next;
    } catch {
      // 名称回显失败不阻断编辑
    }
  }, 300);
}

function locateFromMessage(message: string): null | Selection {
  let found: null | Selection = null;
  const walk = (list: FlowStep[]) => {
    for (const step of list) {
      if (found) return;
      if (step.kind === 'approval') {
        if (
          (step.name && message.includes(step.name)) ||
          message.includes(step.id)
        ) {
          found = { type: 'step', id: step.id };
          return;
        }
      } else {
        const label = gatewayLabel(step.gateway);
        if (
          message.includes(`${label}开始`) ||
          message.includes(`${label}结束`) ||
          message.includes(branchStartCode(step)) ||
          message.includes(branchEndCode(step))
        ) {
          found = { type: 'branch', id: step.id };
          return;
        }
        for (const branch of step.branches) walk(branch.steps);
      }
    }
  };
  walk(document.value.steps);
  if (found) return found;
  const applicantName = document.value.applicant.name;
  if (applicantName && message.includes(applicantName)) {
    return { type: 'applicant' };
  }
  return null;
}

async function handleSave() {
  if (disabled.value) return;
  if (errorIssues.value.length > 0) {
    problemOpen.value = true;
    notify(`存在 ${errorIssues.value.length} 个问题，请先修复`);
    return;
  }
  saving.value = true;
  saveError.value = '';
  try {
    // 保存兜底：事件四字段设计器不编辑，按 nodeCode 把原始定义里存在而结果缺失的字段合并回去
    await saveDesignerJson(
      mergeNodeEvents(originalDef.value, serializeDocument(document.value)),
    );
    markSaved();
    // 新建流程保存后后端才生成 id；回查同一编码的最新版本并回填，
    // 否则再次保存会重复创建流程定义。
    if (!document.value.id) {
      try {
        const history = await getHisListByKey(document.value.flowCode);
        const [firstVersion, ...restVersions] = history;
        const latest = firstVersion
          ? restVersions.reduce((prev, item) => {
              try {
                return BigInt(String(item.id)) > BigInt(String(prev.id))
                  ? item
                  : prev;
              } catch {
                return prev;
              }
            }, firstVersion)
          : undefined;
        if (latest?.id) {
          load({ ...document.value, id: String(latest.id) });
        }
      } catch {
        // 保存已成功，回查失败不影响本次保存结果
      }
    }
    window.message.success('保存成功');
    emit('saved', { id: document.value.id });
  } catch (error) {
    const message =
      (error as { message?: string })?.message ?? '保存失败，请稍后重试';
    saveError.value = message;
    const located = locateFromMessage(message);
    if (located) {
      select(located);
      if (!isDesktop.value) panelOpen.value = true;
    }
  } finally {
    saving.value = false;
  }
}

function handleBack() {
  if (dirty.value) {
    Modal.confirm({
      title: '离开流程设计',
      content: '当前流程有未保存的修改，确认离开？',
      okText: '离开',
      cancelText: '继续编辑',
      onOk: () => emit('close'),
    });
    return;
  }
  emit('close');
}

function handleLocate(issue: FlowIssue) {
  if (issue.stepId) {
    const step = findStep(document.value.steps, issue.stepId);
    if (step?.kind === 'branch') select({ type: 'branch', id: step.id });
    else select({ type: 'step', id: issue.stepId });
  } else select({ type: 'flow' });
  problemOpen.value = false;
  if (!isDesktop.value) panelOpen.value = true;
}

function downloadJson() {
  const json = JSON.stringify(serializeDocument(document.value), null, 2);
  downloadByData(
    new Blob([json], { type: 'application/json' }),
    `${document.value.flowName || 'flow'}.json`,
  );
}

function handleBeforeUnload(event: BeforeUnloadEvent) {
  if (!dirty.value) return;
  event.preventDefault();
  event.returnValue = '';
}

onMounted(async () => {
  window.addEventListener('beforeunload', handleBeforeUnload);
  try {
    const data = props.definitionId
      ? await queryDefById(props.definitionId)
      : await queryDef();
    const def = data as DefJson;
    originalDef.value = def ?? null;
    if (def && props.definitionId && def.isPublish === undefined) {
      const info = await workflowDefinitionInfo(props.definitionId);
      def.isPublish = info.isPublish;
    }
    categoryList.value = def?.categoryList ?? [];
    formPathList.value = def?.formPathList ?? [];
    if (def?.nodeList && def.nodeList.length > 0) {
      load(parseDefinition(def));
    } else {
      const doc = document.value;
      load({
        ...doc,
        flowName: props.initial.flowName || def?.flowName || doc.flowName,
        flowCode: props.initial.flowCode || def?.flowCode || doc.flowCode,
        category: props.initial.category || def?.category || doc.category,
        formPath: props.initial.formPath || def?.formPath || doc.formPath,
        id: props.definitionId ? String(props.definitionId) : null,
      });
    }
  } catch (error) {
    if (error instanceof FlowParseError) {
      loadError.value = error.issues
        .map((issue) =>
          issue.nodeCode
            ? `${issue.message}（${issue.nodeCode}）`
            : issue.message,
        )
        .join('；');
      if (props.definitionId) {
        rebuildDocument.value = {
          ...createEmptyDocument(),
          id: String(props.definitionId),
          flowName: originalDef.value?.flowName ?? '',
          flowCode: originalDef.value?.flowCode ?? '',
          category: originalDef.value?.category,
          formPath: originalDef.value?.formPath,
          version: originalDef.value?.version,
          isPublish: originalDef.value?.isPublish,
        };
      }
    } else {
      loadError.value =
        (error as { message?: string })?.message ?? '加载流程定义失败';
    }
  } finally {
    loading.value = false;
    nextTick(refreshNameMap);
  }
});

function handleRebuild() {
  if (!rebuildDocument.value) return;
  load(rebuildDocument.value);
  rebuildDocument.value = null;
  loadError.value = '';
  select({ type: 'flow' });
  notify('已按当前名称与编码重建空白流程，保存后覆盖原定义');
}

onBeforeUnmount(() => {
  window.removeEventListener('beforeunload', handleBeforeUnload);
  if (nameTimer) clearTimeout(nameTimer);
});

function collectCodes(steps: FlowStep[]): string[] {
  const codes: string[] = [document.value.applicant.id];
  const walk = (list: FlowStep[]) => {
    for (const step of list) {
      codes.push(step.id);
      if (step.kind === 'branch') {
        for (const branch of step.branches) walk(branch.steps);
      }
    }
  };
  walk(steps);
  return codes;
}

function walkApprovals(steps: FlowStep[], visit: (step: ApprovalStep) => void) {
  for (const step of steps) {
    if (step.kind === 'approval') visit(step);
    else {
      for (const branch of step.branches) walkApprovals(branch.steps, visit);
    }
  }
}

function collectFlags(steps: FlowStep[]): Set<string> {
  const flags = new Set<string>(
    (document.value.applicant.permissionFlag ?? []).filter(Boolean),
  );
  walkApprovals(steps, (step) => {
    for (const flag of step.permissionFlag ?? []) {
      if (flag) flags.add(flag);
    }
  });
  return flags;
}

function regenerateStep(step: FlowStep): FlowStep {
  if (step.kind === 'approval') {
    return {
      ...JSON.parse(JSON.stringify(step)),
      id: newNodeCode(),
    };
  }
  const cloned = JSON.parse(JSON.stringify(step)) as typeof step;
  return {
    ...cloned,
    id: newNodeCode(),
    startCode: undefined,
    endCode: undefined,
    branches: cloned.branches.map((branch) => ({
      ...branch,
      id: `branch_${Math.random().toString(36).slice(2, 8)}`,
      steps: branch.steps.map((item) => regenerateStep(item)),
    })),
  };
}
</script>

<template>
  <div class="bg-background flex h-full flex-col">
    <header
      class="bg-card border-border flex shrink-0 flex-wrap items-center gap-2 border-b px-3 py-2"
    >
      <Button type="text" aria-label="返回" @click="handleBack">
        <template #icon><ArrowLeftOutlined /></template>
      </Button>
      <Input
        v-model:value="titleName"
        class="!w-[180px] !border-transparent !px-1 !shadow-none sm:!w-[240px]"
        :disabled="disabled"
        placeholder="流程名称"
      />
      <Tag :color="document.isPublish === 1 ? 'green' : 'default'">
        {{ document.isPublish === 1 ? '已发布' : '未发布' }}
      </Tag>
      <Popover
        :open="problemOpen"
        trigger="click"
        placement="bottomLeft"
        @open-change="(value: boolean) => (problemOpen = value)"
      >
        <Button
          v-if="issues.length > 0"
          type="text"
          size="small"
          :danger="errorIssues.length > 0"
          :class="errorIssues.length === 0 ? '!text-amber-600' : ''"
        >
          <template #icon><ExclamationCircleOutlined /></template>
          {{ issues.length }} 个问题
        </Button>
        <template #content>
          <div
            class="flex max-h-[320px] w-[320px] flex-col gap-1 overflow-y-auto"
          >
            <button
              v-for="(issue, index) in issues"
              :key="index"
              type="button"
              class="hover:bg-muted/60 rounded px-2 py-1 text-left text-xs"
              :class="
                issue.level === 'error' ? 'text-red-500' : 'text-amber-600'
              "
              @click="handleLocate(issue)"
            >
              {{ issue.message }}
            </button>
          </div>
        </template>
      </Popover>
      <div class="flex-1" />
      <Button
        type="text"
        size="small"
        :disabled="!canUndo"
        aria-label="撤销"
        @click="undo"
      >
        <template #icon><UndoOutlined /></template>
      </Button>
      <Button
        type="text"
        size="small"
        :disabled="!canRedo"
        aria-label="重做"
        @click="redo"
      >
        <template #icon><RedoOutlined /></template>
      </Button>
      <Button v-if="!isDesktop" size="small" @click="panelOpen = true">
        属性
      </Button>
      <Button size="small" @click="previewOpen = true">
        <template #icon><EyeOutlined /></template>
        预览
      </Button>
      <DesignerCapabilityDialog />
      <Button
        type="primary"
        size="small"
        :loading="saving"
        :disabled="disabled"
        @click="handleSave"
      >
        <template #icon><SaveOutlined /></template>
        保存
      </Button>
      <Popover trigger="click" placement="bottomRight">
        <Button type="text" size="small" aria-label="更多">
          <template #icon><MoreOutlined /></template>
        </Button>
        <template #content>
          <div class="flex flex-col gap-1">
            <Button type="text" size="small" @click="downloadJson">
              <template #icon><DownloadOutlined /></template>
              下载 JSON
            </Button>
            <Button type="text" size="small" @click="undo">撤销</Button>
            <Button type="text" size="small" @click="redo">重做</Button>
          </div>
        </template>
      </Popover>
    </header>

    <Alert
      v-if="loadError"
      type="error"
      show-icon
      banner
      :message="`流程结构不受支持：${loadError}`"
    />
    <Alert
      v-if="disabled"
      type="warning"
      show-icon
      banner
      message="当前流程已发布，禁止原地编辑；如需修改请复制新版本后再设计。"
    />
    <Alert
      v-if="saveError"
      type="error"
      show-icon
      banner
      closable
      :message="saveError"
      @close="saveError = ''"
    />

    <div class="relative flex min-h-0 flex-1">
      <div v-if="loading" class="flex flex-1 items-center justify-center">
        <Spin tip="加载中" />
      </div>
      <FlowColumn v-else-if="!loadError">
        <ApplicantCard />
        <StepList parent-id="root" :steps="document.steps" />
        <EndCard />
      </FlowColumn>
      <div
        v-else
        class="text-muted-foreground flex flex-1 flex-col items-center justify-center gap-3 p-6 text-sm"
      >
        <template v-if="rebuildDocument">
          <span>请重新搭建流程，或联系管理员检查历史定义结构。</span>
          <Button @click="handleRebuild">重新搭建空白流程</Button>
        </template>
        <span v-else>加载失败，请返回列表后重试。</span>
      </div>

      <aside
        v-if="isDesktop"
        class="bg-card border-border w-[340px] shrink-0 overflow-y-auto border-l p-4"
      >
        <template v-if="!loading">
          <FlowPropertiesPanel
            v-if="selection.type === 'flow'"
            :category-list="categoryList"
            :form-path-list="formPathList"
          />
          <div
            v-else-if="selection.type === 'applicant'"
            class="flex flex-col gap-3"
          >
            <h3 class="text-sm font-semibold">发起人</h3>
            <div class="flex flex-col gap-1">
              <span class="text-muted-foreground text-xs">发起人名称</span>
              <Input v-model:value="applicantName" :disabled="disabled" />
            </div>
            <div class="flex flex-col gap-1">
              <span class="text-muted-foreground text-xs">办理人</span>
              <div>{{ applicantSummary }}</div>
            </div>
            <div class="text-muted-foreground text-xs">
              发起人由流程开始节点隐式映射，不可删除。
            </div>
          </div>
          <ApprovalNodePanel
            v-else-if="selection.type === 'step'"
            :key="selection.id"
          />
          <BranchPanel
            v-else
            :key="
              selection.type === 'condition' ? selection.branchId : selection.id
            "
          />
        </template>
      </aside>
    </div>

    <Drawer
      v-if="!isDesktop"
      :open="panelOpen"
      :placement="isMobile ? 'bottom' : 'right'"
      :width="isMobile ? undefined : 360"
      :height="isMobile ? '85%' : undefined"
      :title="panelTitle"
      @close="panelOpen = false"
    >
      <FlowPropertiesPanel
        v-if="selection.type === 'flow'"
        :category-list="categoryList"
        :form-path-list="formPathList"
      />
      <div
        v-else-if="selection.type === 'applicant'"
        class="flex flex-col gap-3"
      >
        <div class="flex flex-col gap-1">
          <span class="text-muted-foreground text-xs">发起人名称</span>
          <Input v-model:value="applicantName" :disabled="disabled" />
        </div>
        <div class="flex flex-col gap-1">
          <span class="text-muted-foreground text-xs">办理人</span>
          <div>{{ applicantSummary }}</div>
        </div>
      </div>
      <ApprovalNodePanel
        v-else-if="selection.type === 'step'"
        :key="selection.id"
      />
      <BranchPanel
        v-else
        :key="
          selection.type === 'condition' ? selection.branchId : selection.id
        "
      />
    </Drawer>

    <Modal
      v-model:open="previewOpen"
      title="流程预览"
      :footer="null"
      width="760px"
    >
      <FlowPreviewList :document="document" />
    </Modal>
  </div>
</template>
