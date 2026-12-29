import type { TreeVo } from '@/api/workflow/designer/model';
import type {
  FlowDocument,
  FlowIssue,
  Selection,
  WorkflowFieldDescriptor,
} from '@mud/workflow/core';

import type { ComputedRef, Ref } from 'vue';

import { computed } from 'vue';

import { findBusinessFormManifest, validateDocument } from '@mud/workflow/core';

import ApplicantPanel from '../panels/ApplicantPanel.vue';
import ApprovalNodePanel from '../panels/ApprovalNodePanel.vue';
import BranchPanel from '../panels/BranchPanel.vue';
import FlowPropertiesPanel from '../panels/FlowPropertiesPanel.vue';
import NodeKindPanel from '../panels/NodeKindPanel.vue';
import { findApprovalStep } from './use-flow-editor';

export interface FlowDerivedDeps {
  categoryList: Ref<TreeVo[]>;
  commit: (
    mutator: (draft: FlowDocument) => void,
    options?: { historyKey?: string },
  ) => void;
  currentId: ComputedRef<null | string | undefined>;
  document: Ref<FlowDocument>;
  fieldCatalogError: Ref<string>;
  fieldDescriptors: Ref<readonly WorkflowFieldDescriptor[] | undefined>;
  formPathList: Ref<TreeVo[]>;
  previewDocument: Ref<FlowDocument | null>;
  previewStepId: Ref<null | string>;
  selection: Ref<Selection>;
  t: (key: string, args?: Record<string, unknown>) => string;
}

/** 文档校验、问题派生与属性面板选择，全部由 document/fieldDescriptors 推导 */
export function useFlowDerived(deps: FlowDerivedDeps) {
  const {
    categoryList,
    commit,
    currentId,
    document,
    fieldCatalogError,
    fieldDescriptors,
    formPathList,
    previewDocument,
    previewStepId,
    selection,
    t,
  } = deps;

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
  /** ONLINE 未选精确版本只提示不阻断（不再当作硬错误） */
  const onlineVersionWarning = computed<FlowIssue | null>(() => {
    const binding = document.value.formBinding;
    if (
      binding?.kind !== 'ONLINE' ||
      !binding.formId ||
      binding.formVersionId
    ) {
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
  /**
   * 所有发布阻断级 warning（如缺默认分支）：用于发布前拦截与发布页提示，
   * 保存草稿不受影响——阻断只针对「发布」这个不可逆动作。
   */
  const blockingWarnings = computed(() =>
    issues.value.filter(
      (issue) => issue.level === 'warning' && issue.blocking === true,
    ),
  );
  /**
   * 触发保存软拦截 + 三动作引导卡的级别：仅「缺业务描述符」需要给出路，
   * 其余阻断 warning（缺默认分支等）保存时可先存草稿，改由发布门禁拦截。
   */
  const blockingWarning = computed<FlowIssue | undefined>(() =>
    issues.value.find(
      (issue) =>
        issue.level === 'warning' &&
        issue.blocking === true &&
        issue.anchor === 'form',
    ),
  );
  /** 顶部全局 error 横幅：校验错误优先，其次字段目录装载失败（唯一化） */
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

  return {
    blockingWarning,
    blockingWarnings,
    currentId,
    errorBannerText,
    errorsByStep,
    errorIssues,
    hasRootBranch,
    issues,
    onlineVersionWarning,
    panelComponent,
    panelProps,
    previewDetailStep,
    previewSource,
    titleName,
    warningIssues,
  };
}
