<script setup lang="ts">
import type {
  AiToolGrantDeltaResult,
  AiToolItem,
  AiToolRoleOption,
} from '@/api/ai/tool/model';
import type { ID } from '@/api/common';

import type { RoleToolGroup, RoleToolVisibility } from './tool-filter';

import { computed, onMounted, ref, watch } from 'vue';

import { applyAiToolGrantDeltas } from '@/api/ai/tool';
import { useI18n } from '@mud/ui/locales';
import { Button, Checkbox, Input, Select, Spin } from 'antdv-next';

import {
  ALL_CATEGORY,
  buildRoleToolGroups,
  builtinToolCount,
  checkedToolKeysForRole,
  computeRoleGrantDelta,
  countKeyDiff,
  enabledRoleGrants,
  grantableTools,
  TOOL_CATEGORY_CODES,
} from './tool-filter';
import { categoryLabel, effectLabel } from './tool-labels';
import { useRoleOptions } from './use-role-options';

defineOptions({ name: 'RoleToolAssignment' });

const props = defineProps<{
  canEdit: boolean;
  tools: AiToolItem[];
}>();

const emit = defineEmits<{
  busy: [value: boolean];
  dirty: [value: boolean];
  saved: [result: AiToolGrantDeltaResult];
}>();

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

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
const grantable = computed(() => grantableTools(props.tools));
const builtinCount = computed(() => builtinToolCount(props.tools));
const groups = computed(() =>
  buildRoleToolGroups(
    props.tools,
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
  emit('dirty', dirty);
});

watch(saving, (value) => {
  emit('busy', value);
});

watch(
  () => props.tools,
  (tools) => {
    const role = activeRole.value;
    if (!role || roleDirty.value) {
      return;
    }
    const keys = checkedToolKeysForRole(tools, role.id);
    initialKeys.value = new Set(keys);
    checkedKeys.value = new Set(keys);
  },
);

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
  return props.tools.filter(
    (item) =>
      item.requiresGrant &&
      enabledRoleGrants(item).some(
        (grant) => String(grant.roleId) === String(roleId),
      ),
  ).length;
}

function applyRole(role: AiToolRoleOption) {
  activeRole.value = role;
  const keys = checkedToolKeysForRole(props.tools, role.id);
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
  if (!props.canEdit || saving.value) {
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
  if (!props.canEdit || saving.value) {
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

function errorText(caught: unknown, fallback: string) {
  return caught instanceof Error && caught.message ? caught.message : fallback;
}

async function submitDeltas(
  deltas: ReturnType<typeof computeRoleGrantDelta>,
  added: number,
  removed: number,
) {
  if (saving.value) {
    return;
  }
  saving.value = true;
  try {
    const result = await applyAiToolGrantDeltas(deltas);
    const summary: AiToolGrantDeltaResult = {
      addedCount: result?.addedCount ?? added,
      changedToolCount: result?.changedToolCount ?? deltas.length,
      removedCount: result?.removedCount ?? removed,
    };
    window.message.success(
      t('pages.ai.tool.roleMode.saved', {
        added: summary.addedCount,
        removed: summary.removedCount,
      }),
    );
    initialKeys.value = new Set(checkedKeys.value);
    emit('saved', summary);
  } catch (caught) {
    window.message.error(
      errorText(caught, t('pages.ai.tool.roleMode.saveFailed')),
    );
  } finally {
    saving.value = false;
  }
}

function handleSave() {
  const role = activeRole.value;
  if (!role || !props.canEdit || saving.value || !roleDirty.value) {
    return;
  }
  const deltas = computeRoleGrantDelta(props.tools, role.id, checkedKeys.value);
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
    onOk: () => submitDeltas(deltas, added, removed),
    title: t('pages.ai.tool.roleMode.saveTitle'),
  });
}
</script>

<template>
  <div class="flex h-full min-h-0 gap-3">
    <aside
      class="bg-card flex w-72 shrink-0 flex-col gap-2 rounded-lg border p-3"
    >
      <Input
        allow-clear
        data-testid="role-keyword"
        :placeholder="$t('pages.ai.tool.roleMode.roleSearchPlaceholder')"
        :value="roleKeyword"
        @update:value="handleRoleSearch"
      />
      <div class="min-h-0 flex-1 overflow-y-auto">
        <Spin :spinning="loading && roles.length === 0">
          <div
            v-if="roles.length === 0 && !loading"
            class="text-muted-foreground py-6 text-center text-xs"
          >
            {{ $t('pages.ai.tool.roleMode.roleListEmpty') }}
          </div>
          <button
            v-for="role in roles"
            :key="String(role.id)"
            class="flex w-full items-center justify-between gap-2 rounded-md px-2 py-1.5 text-left text-sm"
            :class="[
              String(activeRole?.id) === String(role.id)
                ? 'bg-primary/10 text-primary'
                : 'hover:bg-muted',
              saving ? 'cursor-not-allowed opacity-60' : 'cursor-pointer',
            ]"
            :data-role-id="String(role.id)"
            :disabled="saving"
            type="button"
            @click="selectRole(role)"
          >
            <span class="min-w-0 truncate">{{ role.name }}</span>
            <span class="text-muted-foreground shrink-0 text-xs">
              {{
                $t('pages.ai.tool.roleMode.roleBadge', {
                  count: roleToolCount(role.id),
                })
              }}
            </span>
          </button>
        </Spin>
      </div>
      <Button
        v-if="hasMore"
        block
        :loading="loadingMore"
        size="small"
        @click="loadMoreRoles"
      >
        {{ $t('pages.ai.tool.roleMode.loadMore') }}
      </Button>
    </aside>

    <section
      class="bg-card flex min-h-0 min-w-0 flex-1 flex-col gap-3 rounded-lg border p-3"
    >
      <div
        v-if="!activeRole"
        class="text-muted-foreground flex flex-1 items-center justify-center text-sm"
      >
        {{ $t('pages.ai.tool.roleMode.noRoleSelected') }}
      </div>
      <template v-else>
        <div class="flex flex-wrap items-center gap-2">
          <div class="text-sm font-medium">{{ activeRoleText }}</div>
          <span
            class="text-muted-foreground text-xs"
            data-testid="role-selection-summary"
          >
            {{
              $t('pages.ai.tool.roleMode.selectedSummary', {
                added: diffSummary.added,
                checked: checkedKeys.size,
                removed: diffSummary.removed,
              })
            }}
          </span>
          <span class="flex-1"></span>
          <Button
            data-testid="discard-role-changes"
            :disabled="!roleDirty || saving"
            size="small"
            @click="discardChanges"
          >
            {{ $t('pages.ai.tool.roleMode.discardChanges') }}
          </Button>
          <Button
            v-if="canEdit"
            data-testid="save-role-changes"
            :disabled="!roleDirty"
            :loading="saving"
            size="small"
            type="primary"
            @click="handleSave"
          >
            {{
              saving
                ? $t('pages.ai.tool.roleMode.saving')
                : $t('pages.ai.tool.roleMode.saveChanges')
            }}
          </Button>
        </div>

        <div class="flex flex-wrap items-center gap-2">
          <Input
            allow-clear
            class="max-w-64"
            data-testid="role-tool-keyword"
            :placeholder="$t('pages.ai.tool.roleMode.toolSearchPlaceholder')"
            :value="toolKeyword"
            @update:value="handleToolKeyword"
          />
          <Select
            class="w-36"
            data-testid="role-source-filter"
            :options="sourceChoices"
            :value="sourceFilter"
            @update:value="handleSourceChange"
          />
          <Select
            class="w-32"
            data-testid="role-visibility-filter"
            :options="visibilityChoices"
            :value="visibility"
            @update:value="handleVisibilityChange"
          />
          <span class="flex-1"></span>
          <span v-if="builtinCount > 0" class="text-muted-foreground text-xs">
            {{
              $t('pages.ai.tool.roleMode.grantableHint', {
                count: builtinCount,
              })
            }}
          </span>
        </div>

        <div class="min-h-0 flex-1 overflow-y-auto">
          <div
            v-if="grantable.length === 0"
            class="text-muted-foreground py-10 text-center text-sm"
          >
            {{ $t('pages.ai.tool.roleMode.noGrantableTools') }}
          </div>
          <div
            v-else-if="groups.length === 0"
            class="text-muted-foreground py-10 text-center text-sm"
          >
            {{ $t('pages.ai.tool.roleMode.noMatchedTools') }}
          </div>
          <div
            v-for="group in groups"
            :key="group.key"
            class="mb-3"
            :data-group="group.key"
          >
            <div
              class="bg-muted/40 flex items-center gap-2 rounded-md px-2 py-1.5"
            >
              <span class="text-sm font-medium">{{ groupLabel(group) }}</span>
              <span class="text-muted-foreground text-xs">
                {{
                  $t('pages.ai.tool.roleMode.groupSummary', {
                    checked: group.checkedCount,
                    total: group.totalCount,
                  })
                }}
              </span>
              <span class="flex-1"></span>
              <Button
                :disabled="!canEdit || saving"
                size="small"
                :title="
                  toolFiltersActive
                    ? $t('pages.ai.tool.roleMode.groupVisibleHint')
                    : undefined
                "
                type="link"
                @click="toggleGroup(group)"
              >
                {{ groupToggleLabel(group) }}
              </Button>
            </div>
            <div class="mt-1 flex flex-col">
              <label
                v-for="tool in group.tools"
                :key="tool.toolKey"
                class="hover:bg-muted/30 flex cursor-pointer items-center gap-2 rounded-md px-2 py-1.5 text-sm"
                :data-tool-key="tool.toolKey"
              >
                <Checkbox
                  :checked="isChecked(tool.toolKey)"
                  :disabled="!canEdit || saving"
                  @update:checked="
                    (checked) => setToolChecked(tool.toolKey, Boolean(checked))
                  "
                />
                <span class="min-w-0 truncate">{{ tool.displayName }}</span>
                <span
                  class="text-muted-foreground min-w-0 truncate font-mono text-xs"
                >
                  {{ tool.name }}
                </span>
                <span class="flex-1"></span>
                <span
                  v-if="effectText(tool)"
                  class="text-muted-foreground shrink-0 text-xs"
                >
                  {{ effectText(tool) }}
                </span>
              </label>
            </div>
          </div>
        </div>
      </template>
    </section>
  </div>
</template>
