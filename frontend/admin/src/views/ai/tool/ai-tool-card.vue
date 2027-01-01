<script setup lang="ts">
import type { AiToolItem } from '@/api/ai/tool/model';
import type { CardActionItem } from '@mud/ui/business/entity-card';

import { computed } from 'vue';

import {
  CardActions,
  EntityCard,
  TagOverflowGroup,
} from '@mud/ui/business/entity-card';
import { IconifyIcon } from '@mud/ui/icons';
import { useI18n } from '@mud/ui/locales';
import { useClipboard } from '@vueuse/core';
import { Checkbox, Tag } from 'antdv-next';

import { toolIcon } from './data';
import {
  activeRoleCount,
  invalidRoleGrants,
  toolGrantState,
} from './tool-filter';
import { categoryLabel, effectLabel, roleGrantLabel } from './tool-labels';

defineOptions({ name: 'AiToolCard' });

const props = withDefaults(
  defineProps<{
    actions: CardActionItem[];
    canSelect?: boolean;
    record: AiToolItem;
    selected?: boolean;
  }>(),
  { canSelect: false, selected: false },
);

const emit = defineEmits<{
  cleanInvalid: [record: AiToolItem];
  detail: [record: AiToolItem];
  toggleSelect: [toolKey: string, checked: boolean];
}>();

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

const { copy } = useClipboard({ legacy: true });

const icon = computed(() => toolIcon(props.record.categoryCode));
const sourceText = computed(() => categoryLabel(t, props.record.categoryCode));
const effectText = computed(() => effectLabel(t, props.record.effectKind));
const grantState = computed(() => toolGrantState(props.record));
const activeCount = computed(() => activeRoleCount(props.record));
const invalidGrants = computed(() => invalidRoleGrants(props.record));
const hasActions = computed(() =>
  props.actions.some((action) => !action.hidden),
);

const statusText = computed(() => {
  if (grantState.value === 'grantFree') {
    return t('pages.ai.tool.status.grantFree');
  }
  if (grantState.value === 'superAdminOnly') {
    return t('pages.ai.tool.status.superAdminOnly');
  }
  return t('pages.ai.tool.status.granted', { count: activeCount.value });
});

const statusDotClass = computed(() => {
  if (grantState.value === 'grantFree') {
    return 'bg-emerald-500';
  }
  return grantState.value === 'superAdminOnly' ? 'bg-amber-500' : 'bg-primary';
});

const statusHint = computed(() => {
  if (grantState.value === 'grantFree') {
    return t('pages.ai.tool.status.grantFreeHint');
  }
  if (grantState.value === 'superAdminOnly') {
    return t('pages.ai.tool.status.superAdminOnlyHint');
  }
  return t('pages.ai.tool.status.grantedRoles', { count: activeCount.value });
});

const roleTags = computed(() =>
  (props.record.roleGrants ?? []).map((grant) => ({
    color: grant.state === 'enabled' ? undefined : 'orange',
    key: `${grant.roleId}-${grant.state}`,
    label: roleGrantLabel(t, grant),
  })),
);

async function copyIdentifier() {
  try {
    await copy(props.record.name);
    window.message.success(t('pages.ai.tool.card.copied'));
  } catch {
    window.message.error(t('pages.ai.tool.card.copyFailed'));
  }
}
</script>

<template>
  <EntityCard :description="record.description" :selected="selected">
    <template #identity>
      <div class="flex min-w-0 flex-1 items-start gap-2.5">
        <Checkbox
          v-if="canSelect"
          class="mt-1.5 transition-opacity"
          :class="
            selected
              ? 'opacity-100'
              : 'opacity-0 group-hover:opacity-100 focus-within:opacity-100'
          "
          :checked="selected"
          @update:checked="
            (checked) => emit('toggleSelect', record.toolKey, Boolean(checked))
          "
        />
        <span
          class="bg-muted flex size-9 shrink-0 items-center justify-center rounded-lg"
        >
          <IconifyIcon class="size-5" :icon="icon" />
        </span>
        <div class="min-w-0 flex-1">
          <button
            class="block max-w-full cursor-pointer truncate text-left text-sm font-medium hover:underline"
            data-card-title
            :title="record.displayName"
            type="button"
            @click="emit('detail', record)"
          >
            {{ record.displayName }}
          </button>
          <div
            class="text-muted-foreground mt-0.5 flex min-w-0 items-center gap-1 text-xs"
          >
            <span class="min-w-0 truncate font-mono" :title="record.name">
              {{ record.name }}
            </span>
            <button
              class="hover:text-foreground inline-flex shrink-0 cursor-pointer items-center"
              :aria-label="$t('pages.ai.tool.card.copyIdentifier')"
              :title="$t('pages.ai.tool.card.copyIdentifier')"
              type="button"
              @click="copyIdentifier"
            >
              <IconifyIcon class="size-3.5" icon="lucide:copy" />
            </button>
          </div>
        </div>
      </div>
    </template>

    <template #corner>
      <span
        class="bg-muted/50 inline-flex shrink-0 items-center gap-1 rounded-full px-2 py-0.5 text-xs whitespace-nowrap"
        :data-status="grantState"
        :title="statusHint"
      >
        <span class="size-1.5 shrink-0 rounded-full" :class="statusDotClass" />
        <span>{{ statusText }}</span>
      </span>
      <span
        v-if="invalidGrants.length > 0"
        class="text-warning inline-flex shrink-0 items-center"
        :title="
          $t('pages.ai.tool.status.invalidWarning', {
            count: invalidGrants.length,
          })
        "
      >
        <IconifyIcon class="size-3.5" icon="lucide:alert-triangle" />
      </span>
    </template>

    <template #tags>
      <Tag>{{ sourceText }}</Tag>
      <span v-if="record.groupName" class="text-muted-foreground text-xs">
        {{ record.groupName }}
      </span>
      <Tag v-if="effectText">{{ effectText }}</Tag>
    </template>

    <template #meta>
      <div class="flex flex-wrap items-center gap-1.5">
        <template v-if="!record.requiresGrant">
          <span class="text-muted-foreground">
            {{ $t('pages.ai.tool.status.openToLoggedIn') }}
          </span>
        </template>
        <template v-else>
          <span class="text-muted-foreground shrink-0">
            {{
              activeCount === 0
                ? $t('pages.ai.tool.status.grantedZero')
                : $t('pages.ai.tool.status.grantedRoles', {
                    count: activeCount,
                  })
            }}
          </span>
          <TagOverflowGroup
            v-if="roleTags.length > 0"
            :items="roleTags"
            :max="1"
          />
          <button
            v-if="invalidGrants.length > 0"
            class="text-warning cursor-pointer text-xs hover:underline"
            type="button"
            @click="emit('cleanInvalid', record)"
          >
            {{ $t('pages.ai.tool.status.cleanInvalid') }}
          </button>
        </template>
      </div>
    </template>

    <template v-if="hasActions" #actions>
      <CardActions :items="actions" />
    </template>
  </EntityCard>
</template>
