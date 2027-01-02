import type {
  AiToolGrantDeltaResult,
  AiToolItem,
  AiToolRoleOption,
} from '@/api/ai/tool/model';
import type { ID } from '@/api/common';

import type {
  RoleToolGroup,
  RoleToolVisibility,
} from './role-assignment-model';

import { computed, onMounted, ref, watch } from 'vue';

import {
  buildRoleToolGroups,
  checkedToolKeysForRole,
  computeRoleGrantDelta,
  countKeyDiff,
} from './role-assignment-model';
import { submitRoleGrantSave } from './role-assignment-save';
import {
  ALL_CATEGORY,
  builtinToolCount,
  enabledRoleGrants,
  grantableTools,
  TOOL_CATEGORY_CODES,
} from './tool-filter';
import { categoryLabel, effectLabel } from './tool-labels';
import { useRoleOptions } from './use-role-options';

export interface RoleToolAssignmentOptions {
  canEdit: () => boolean;
  emitBusy: (value: boolean) => void;
  emitDirty: (value: boolean) => void;
  emitSaved: (result: AiToolGrantDeltaResult) => void;
  t: (key: string, params?: Record<string, unknown>) => string;
  tools: () => AiToolItem[];
}

/** 按角色批量授权的状态与操作（组件只保留模板与事件转发） */
export function useRoleToolAssignment(options: RoleToolAssignmentOptions) {
  const { t, tools } = options;
  const { hasMore, loading, loadingMore, loadMore, reload, roles, search } =
    useRoleOptions(() => {
      window.message.error(t('pages.ai.tool.roleMode.roleListFailed'));
    });

  const roleKeyword = ref('');
  const activeRole = ref<AiToolRoleOption | null>(null);
  const initialKeys = ref<Set<string>>(new Set());
  const checkedKeys = ref<Set<string>>(new Set());
  const saving = ref(false);

  const toolKeyword = ref('');
  const sourceFilter = ref(ALL_CATEGORY);
  const visibility = ref<RoleToolVisibility>('all');
  const toolFiltersActive = computed(
    () =>
      toolKeyword.value.trim() !== '' ||
      sourceFilter.value !== ALL_CATEGORY ||
      visibility.value !== 'all',
  );

  const diffSummary = computed(() =>
    countKeyDiff(initialKeys.value, checkedKeys.value),
  );
  const roleDirty = computed(
    () => diffSummary.value.added > 0 || diffSummary.value.removed > 0,
  );
  const grantable = computed(() => grantableTools(tools()));
  const builtinCount = computed(() => builtinToolCount(tools()));
  const groups = computed(() =>
    buildRoleToolGroups(
      tools(),
      {
        category: sourceFilter.value,
        keyword: toolKeyword.value,
        visibility: visibility.value,
      },
      checkedKeys.value,
    ),
  );
  const activeRoleText = computed(() => {
    const role = activeRole.value;
    if (!role) {
      return '';
    }
    return role.code
      ? t('pages.ai.tool.roleMode.currentRoleCode', {
          code: role.code,
          name: role.name,
        })
      : t('pages.ai.tool.roleMode.currentRole', { name: role.name });
  });
  const sourceChoices = computed(() => [
    { label: t('pages.ai.tool.filter.all'), value: ALL_CATEGORY },
    ...TOOL_CATEGORY_CODES.map((code) => ({
      label: categoryLabel(t, code),
      value: code,
    })),
  ]);
  const visibilityChoices = computed(() => [
    { label: t('pages.ai.tool.roleMode.filterAll'), value: 'all' },
    { label: t('pages.ai.tool.roleMode.filterGranted'), value: 'granted' },
    { label: t('pages.ai.tool.roleMode.filterUngranted'), value: 'ungranted' },
  ]);

  watch(roleDirty, (dirty) => {
    options.emitDirty(dirty);
  });

  watch(saving, (value) => {
    options.emitBusy(value);
  });

  watch(tools, (next) => {
    const role = activeRole.value;
    if (!role || roleDirty.value) {
      return;
    }
    const keys = checkedToolKeysForRole(next, role.id);
    initialKeys.value = new Set(keys);
    checkedKeys.value = new Set(keys);
  });

  onMounted(() => {
    void reload();
  });

  function handleRoleSearch(value: string) {
    roleKeyword.value = value;
    search(value);
  }

  function loadMoreRoles() {
    void loadMore();
  }

  function roleToolCount(roleId: ID) {
    return tools().filter(
      (item) =>
        item.requiresGrant &&
        enabledRoleGrants(item).some(
          (grant) => String(grant.roleId) === String(roleId),
        ),
    ).length;
  }

  function applyRole(role: AiToolRoleOption) {
    activeRole.value = role;
    const keys = checkedToolKeysForRole(tools(), role.id);
    initialKeys.value = new Set(keys);
    checkedKeys.value = new Set(keys);
  }

  function selectRole(role: AiToolRoleOption) {
    if (saving.value) {
      return;
    }
    if (String(activeRole.value?.id) === String(role.id)) {
      return;
    }
    if (roleDirty.value) {
      window.modal.confirm({
        cancelText: t('pages.common.cancel'),
        content: t('pages.ai.tool.roleMode.unsavedContent'),
        okText: t('pages.common.confirm'),
        onOk: () => {
          applyRole(role);
        },
        title: t('pages.ai.tool.roleMode.unsavedTitle'),
      });
      return;
    }
    applyRole(role);
  }

  function groupLabel(group: RoleToolGroup) {
    const base = categoryLabel(t, group.categoryCode);
    return group.groupName ? `${base} · ${group.groupName}` : base;
  }

  function effectText(tool: AiToolItem) {
    return effectLabel(t, tool.effectKind);
  }

  function isChecked(toolKey: string) {
    return checkedKeys.value.has(toolKey);
  }

  function setToolChecked(toolKey: string, checked: boolean) {
    if (!options.canEdit() || saving.value) {
      return;
    }
    const next = new Set(checkedKeys.value);
    if (checked) {
      next.add(toolKey);
    } else {
      next.delete(toolKey);
    }
    checkedKeys.value = next;
  }

  function groupAllChecked(group: RoleToolGroup) {
    return (
      group.tools.length > 0 &&
      group.tools.every((tool) => checkedKeys.value.has(tool.toolKey))
    );
  }

  /** 筛选启用时全选仅作用于组内可见工具，按钮文案同步说明范围 */
  function groupToggleLabel(group: RoleToolGroup) {
    if (groupAllChecked(group)) {
      return toolFiltersActive.value
        ? t('pages.ai.tool.roleMode.clearGroupVisible', {
            count: group.tools.length,
          })
        : t('pages.ai.tool.roleMode.clearGroup');
    }
    return toolFiltersActive.value
      ? t('pages.ai.tool.roleMode.selectGroupVisible', {
          count: group.tools.length,
        })
      : t('pages.ai.tool.roleMode.selectGroup');
  }

  function toggleGroup(group: RoleToolGroup) {
    if (!options.canEdit() || saving.value) {
      return;
    }
    const next = new Set(checkedKeys.value);
    const shouldCheck = !groupAllChecked(group);
    for (const tool of group.tools) {
      if (shouldCheck) {
        next.add(tool.toolKey);
      } else {
        next.delete(tool.toolKey);
      }
    }
    checkedKeys.value = next;
  }

  function handleToolKeyword(value: unknown) {
    toolKeyword.value = String(value ?? '');
  }

  function handleSourceChange(value: unknown) {
    sourceFilter.value = String(value ?? ALL_CATEGORY);
  }

  function handleVisibilityChange(value: unknown) {
    visibility.value = String(value ?? 'all') as RoleToolVisibility;
  }

  function discardChanges() {
    if (saving.value) {
      return;
    }
    checkedKeys.value = new Set(initialKeys.value);
  }

  function handleSave() {
    const role = activeRole.value;
    if (!role || !options.canEdit() || saving.value || !roleDirty.value) {
      return;
    }
    const deltas = computeRoleGrantDelta(tools(), role.id, checkedKeys.value);
    if (deltas.length === 0) {
      return;
    }
    const added = diffSummary.value.added;
    const removed = diffSummary.value.removed;
    window.modal.confirm({
      cancelText: t('pages.common.cancel'),
      content: t('pages.ai.tool.roleMode.saveConfirmContent', {
        added,
        name: role.name,
        removed,
      }),
      okText: t('pages.ai.tool.roleMode.saveConfirmOk'),
      onOk: () =>
        submitRoleGrantSave({
          added,
          checkedKeys,
          deltas,
          emitSaved: options.emitSaved,
          initialKeys,
          removed,
          saving,
          t,
        }),
      title: t('pages.ai.tool.roleMode.saveTitle'),
    });
  }

  return {
    activeRole,
    activeRoleText,
    builtinCount,
    checkedKeys,
    diffSummary,
    discardChanges,
    effectText,
    grantable,
    groupLabel,
    groupToggleLabel,
    groups,
    handleRoleSearch,
    handleSave,
    handleSourceChange,
    handleToolKeyword,
    handleVisibilityChange,
    hasMore,
    isChecked,
    loadMoreRoles,
    loading,
    loadingMore,
    roleDirty,
    roleKeyword,
    roleToolCount,
    roles,
    saving,
    selectRole,
    setToolChecked,
    sourceChoices,
    sourceFilter,
    toggleGroup,
    toolFiltersActive,
    toolKeyword,
    visibility,
    visibilityChoices,
  };
}
