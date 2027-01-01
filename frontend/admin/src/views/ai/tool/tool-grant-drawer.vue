<script setup lang="ts">
import type { AiToolItem } from '@/api/ai/tool/model';
import type { ID } from '@/api/common';

import { computed, nextTick, ref, useTemplateRef, watch } from 'vue';

import { saveAiToolGrant } from '@/api/ai/tool';
import { TagOverflowGroup } from '@mud/ui/business/entity-card';
import { IconifyIcon } from '@mud/ui/icons';
import { useI18n } from '@mud/ui/locales';
import { useClipboard } from '@vueuse/core';
import { Button, Drawer, Radio, RadioGroup, Tag } from 'antdv-next';

import { computeRoleChanges } from './role-assignment-model';
import ToolRoleMultiSelect from './role-multi-select.vue';
import ToolDetailPanel from './tool-detail-panel.vue';
import { enabledRoleGrants, invalidRoleGrants } from './tool-filter';
import { roleGrantLabel } from './tool-labels';

defineOptions({ name: 'ToolGrantDrawer' });

const props = defineProps<{
  canEdit: boolean;
  initialTab?: DrawerTab;
  open: boolean;
  tool: AiToolItem | null;
}>();
const emit = defineEmits<{
  navigate: [target: 'agents' | 'mcp'];
  saved: [];
  'update:open': [value: boolean];
}>();
type DrawerTab = 'detail' | 'grant';
type DrawerPolicy = 'specified' | 'superAdminOnly';

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

const { copy } = useClipboard({ legacy: true });

const activeTab = ref<DrawerTab>('grant');
const policy = ref<DrawerPolicy>('specified');
const selectedRoleIds = ref<ID[]>([]);
const saving = ref(false);
const roleSelectRef =
  useTemplateRef<InstanceType<typeof ToolRoleMultiSelect>>('roleSelectRef');

const enabledGrants = computed(() =>
  props.tool ? enabledRoleGrants(props.tool) : [],
);
const invalidGrants = computed(() =>
  props.tool ? invalidRoleGrants(props.tool) : [],
);
const originalEnabledIds = computed(() =>
  enabledGrants.value.map((grant) => grant.roleId),
);
const targetRoleIds = computed<ID[]>(() =>
  policy.value === 'superAdminOnly' ? [] : selectedRoleIds.value,
);
const roleChanges = computed(() =>
  computeRoleChanges(originalEnabledIds.value, targetRoleIds.value),
);
const hasRoleChanges = computed(
  () =>
    roleChanges.value.addedIds.length > 0 ||
    roleChanges.value.removedIds.length > 0,
);
const pendingCleanup = computed(
  () => props.canEdit && invalidGrants.value.length > 0,
);
/** 存在未保存的用户修改：关闭时需确认 */
const dirty = computed(() => props.canEdit && hasRoleChanges.value);
const canSave = computed(
  () =>
    props.canEdit &&
    Boolean(props.tool) &&
    (hasRoleChanges.value || pendingCleanup.value),
);
const policyWarnCount = computed(() =>
  policy.value === 'superAdminOnly' ? originalEnabledIds.value.length : 0,
);
const availableTabs = computed<DrawerTab[]>(() =>
  props.tool?.requiresGrant ? ['grant', 'detail'] : ['detail'],
);

async function syncFromTool() {
  const tool = props.tool;
  if (!tool) {
    return;
  }
  activeTab.value = tool.requiresGrant
    ? (props.initialTab ?? 'grant')
    : 'detail';
  const enabled = enabledRoleGrants(tool).map((grant) => grant.roleId);
  selectedRoleIds.value = [...enabled];
  policy.value =
    tool.requiresGrant && enabled.length === 0 ? 'superAdminOnly' : 'specified';
  await nextTick();
  roleSelectRef.value?.rememberGrants(tool.roleGrants ?? []);
  if (tool.requiresGrant) {
    void roleSelectRef.value?.reload();
  }
}

watch(
  () => [props.open, props.tool?.toolKey ?? ''] as const,
  ([open]) => {
    if (open) {
      void syncFromTool();
    }
  },
  { immediate: true },
);

function handlePolicyChange(value: unknown) {
  policy.value = value === 'superAdminOnly' ? 'superAdminOnly' : 'specified';
}

function handleSelectedChange(value: ID[]) {
  selectedRoleIds.value = value ?? [];
}

function roleName(id: ID) {
  const matched = props.tool?.roleGrants.find(
    (grant) => String(grant.roleId) === String(id),
  );
  if (matched?.roleName) {
    return matched.roleName;
  }
  return roleSelectRef.value?.nameOf(id) ?? `#${id}`;
}

function roleSummaryTags(ids: ID[]) {
  return ids.map((id) => ({
    key: String(id),
    label: roleName(id),
  }));
}

function errorText(caught: unknown, fallback: string) {
  return caught instanceof Error && caught.message ? caught.message : fallback;
}

async function copyIdentifier() {
  if (!props.tool) {
    return;
  }
  try {
    await copy(props.tool.name);
    window.message.success(t('pages.ai.tool.card.copied'));
  } catch {
    window.message.error(t('pages.ai.tool.card.copyFailed'));
  }
}

async function handleSave() {
  const tool = props.tool;
  if (!tool || !canSave.value || saving.value) {
    return;
  }
  saving.value = true;
  try {
    await saveAiToolGrant({
      roleIds: [...targetRoleIds.value],
      toolKey: tool.toolKey,
    });
    window.message.success(t('pages.ai.tool.drawer.saved'));
    emit('saved');
    emit('update:open', false);
  } catch (caught) {
    window.message.error(
      errorText(caught, t('pages.ai.tool.drawer.saveFailed')),
    );
  } finally {
    saving.value = false;
  }
}

function requestClose() {
  if (saving.value) {
    return;
  }
  if (!dirty.value) {
    emit('update:open', false);
    return;
  }
  window.modal.confirm({
    cancelText: t('pages.common.cancel'),
    content: t('pages.ai.tool.drawer.discardContent'),
    okText: t('pages.common.confirm'),
    onOk: () => {
      emit('update:open', false);
    },
    title: t('pages.ai.tool.drawer.discardTitle'),
  });
}
</script>

<template>
  <Drawer
    :closable="!saving"
    :mask-closable="!saving"
    :open="open"
    :title="tool?.displayName ?? ''"
    :width="600"
    @close="requestClose"
  >
    <div v-if="tool" class="flex h-full min-h-0 flex-col gap-3">
      <div class="text-muted-foreground flex items-center gap-1.5 text-xs">
        <span class="min-w-0 truncate font-mono">{{ tool.name }}</span>
        <button
          class="hover:text-foreground inline-flex shrink-0 cursor-pointer items-center"
          :aria-label="$t('pages.ai.tool.card.copyIdentifier')"
          type="button"
          @click="copyIdentifier"
        >
          <IconifyIcon class="size-3.5" icon="lucide:copy" />
        </button>
      </div>

      <div class="flex gap-4 border-b text-xs font-medium">
        <button
          v-for="tab in availableTabs"
          :key="tab"
          class="cursor-pointer border-b-2 pb-2"
          :class="
            activeTab === tab
              ? 'border-primary text-primary'
              : 'text-muted-foreground border-transparent'
          "
          :data-tab="tab"
          type="button"
          @click="activeTab = tab"
        >
          {{
            tab === 'grant'
              ? $t('pages.ai.tool.drawer.tabGrant')
              : $t('pages.ai.tool.drawer.tabDetail')
          }}
        </button>
      </div>

      <div class="min-h-0 flex-1 overflow-y-auto pr-1">
        <div
          v-if="activeTab === 'grant' && tool.requiresGrant"
          class="flex flex-col gap-4 text-sm"
        >
          <div class="flex flex-col gap-2">
            <div class="font-medium">
              {{ $t('pages.ai.tool.drawer.policyLabel') }}
            </div>
            <template v-if="canEdit">
              <RadioGroup
                data-testid="grant-policy"
                :disabled="saving"
                :value="policy"
                @update:value="handlePolicyChange"
              >
                <Radio value="specified">
                  {{ $t('pages.ai.tool.drawer.policySpecified') }}
                </Radio>
                <Radio value="superAdminOnly">
                  {{ $t('pages.ai.tool.drawer.policySuperAdmin') }}
                </Radio>
              </RadioGroup>
              <div
                v-if="policy === 'superAdminOnly'"
                class="text-muted-foreground text-xs leading-5"
              >
                {{ $t('pages.ai.tool.drawer.policySuperAdminHint') }}
                <span
                  v-if="policyWarnCount > 0"
                  class="text-warning block"
                  data-testid="policy-super-warning"
                >
                  {{
                    $t('pages.ai.tool.drawer.policySuperAdminWarn', {
                      count: policyWarnCount,
                    })
                  }}
                </span>
              </div>
            </template>
            <div v-else class="flex items-center gap-2 text-xs">
              <Tag>
                {{
                  policy === 'superAdminOnly'
                    ? $t('pages.ai.tool.drawer.policySuperAdmin')
                    : $t('pages.ai.tool.drawer.policySpecified')
                }}
              </Tag>
            </div>
          </div>

          <div v-show="policy === 'specified'" class="flex flex-col gap-1.5">
            <div class="text-muted-foreground text-xs">
              {{ $t('pages.ai.tool.drawer.roleLabel') }}
            </div>
            <ToolRoleMultiSelect
              ref="roleSelectRef"
              :disabled="!canEdit || policy === 'superAdminOnly' || saving"
              :model-value="selectedRoleIds"
              @update:model-value="handleSelectedChange"
            />
          </div>

          <div
            v-if="invalidGrants.length > 0"
            class="border-warning/40 bg-warning/10 text-warning flex flex-col gap-1 rounded-md border px-3 py-2 text-xs"
            data-testid="invalid-grants"
          >
            <div class="font-medium">
              {{ $t('pages.ai.tool.drawer.invalidTitle') }}
            </div>
            <div>
              {{
                $t('pages.ai.tool.drawer.invalidHint', {
                  count: invalidGrants.length,
                })
              }}
            </div>
            <ul class="list-disc pl-4">
              <li
                v-for="grant in invalidGrants"
                :key="String(grant.roleId)"
                class="break-all"
              >
                {{ roleGrantLabel(t, grant) }}
              </li>
            </ul>
          </div>
        </div>

        <ToolDetailPanel
          v-else
          :tool="tool"
          @navigate="(target) => emit('navigate', target)"
        />
      </div>

      <div
        class="border-border bg-card flex shrink-0 flex-col gap-2 border-t pt-3"
      >
        <div
          v-if="activeTab === 'grant' && tool.requiresGrant"
          class="flex flex-col gap-1 text-xs"
          data-testid="change-summary"
        >
          <span class="text-muted-foreground">
            {{ $t('pages.ai.tool.drawer.changeSummaryTitle') }}
          </span>
          <template v-if="hasRoleChanges || pendingCleanup">
            <div
              v-if="roleChanges.addedIds.length > 0"
              class="flex flex-wrap items-center gap-1.5"
              data-testid="summary-added"
            >
              <span class="text-emerald-600">
                {{
                  $t('pages.ai.tool.drawer.changeAdd', {
                    count: roleChanges.addedIds.length,
                  })
                }}
              </span>
              <TagOverflowGroup
                :items="roleSummaryTags(roleChanges.addedIds)"
                :max="3"
              />
            </div>
            <div
              v-if="roleChanges.removedIds.length > 0"
              class="flex flex-wrap items-center gap-1.5"
              data-testid="summary-removed"
            >
              <span class="text-red-600">
                {{
                  $t('pages.ai.tool.drawer.changeRemove', {
                    count: roleChanges.removedIds.length,
                  })
                }}
              </span>
              <TagOverflowGroup
                :items="roleSummaryTags(roleChanges.removedIds)"
                :max="3"
              />
            </div>
            <div v-if="!hasRoleChanges && pendingCleanup" class="text-warning">
              {{
                $t('pages.ai.tool.drawer.invalidHint', {
                  count: invalidGrants.length,
                })
              }}
            </div>
          </template>
          <span v-else class="text-muted-foreground">
            {{ $t('pages.ai.tool.drawer.noChanges') }}
          </span>
        </div>

        <div class="flex items-center justify-end gap-2">
          <span v-if="!canEdit" class="text-muted-foreground mr-auto text-xs">
            {{ $t('pages.ai.tool.drawer.readonlyHint') }}
          </span>
          <Button :disabled="saving" @click="requestClose">
            {{ $t('pages.common.cancel') }}
          </Button>
          <Button
            v-if="canEdit"
            data-testid="save-grant"
            :disabled="!canSave || saving"
            :loading="saving"
            type="primary"
            @click="handleSave"
          >
            {{
              saving
                ? $t('pages.ai.tool.drawer.saving')
                : $t('pages.ai.tool.drawer.save')
            }}
          </Button>
        </div>
      </div>
    </div>
    <div v-else class="text-muted-foreground text-xs">
      {{ $t('pages.ai.tool.page.empty') }}
    </div>
  </Drawer>
</template>
