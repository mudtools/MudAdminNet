<script setup lang="ts">
import type { AiToolGrantDeltaResult, AiToolItem } from '@/api/ai/tool/model';

import { useI18n } from '@mud/ui/locales';
import { Button, Checkbox, Input, Select, Spin } from 'antdv-next';

import { useRoleToolAssignment } from './use-role-tool-assignment';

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

const {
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
} = useRoleToolAssignment({
  canEdit: () => props.canEdit,
  emitBusy: (value) => emit('busy', value),
  emitDirty: (value) => emit('dirty', value),
  emitSaved: (result) => emit('saved', result),
  t,
  tools: () => props.tools,
});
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
