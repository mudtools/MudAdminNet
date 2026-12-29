<script lang="ts" setup>
import type { WorkflowEditorApi } from '../../composables/workflow-editor-types';

import { computed, h, ref } from 'vue';
import { useI18n } from 'vue-i18n';

import {
  AppstoreOutlined,
  DownOutlined,
  MenuFoldOutlined,
  MenuUnfoldOutlined,
  NodeIndexOutlined,
  PlusOutlined,
  SearchOutlined,
} from '@antdv-next/icons';
import { Input, Segmented, Tooltip } from 'antdv-next';

import { resolvePositions } from './workflow-graph-model';
import { nodeAccentColor, nodeTypeIcon } from './workflow-node-style';

defineOptions({ name: 'OrchestrationPalette' });

const props = defineProps<{ editor: WorkflowEditorApi }>();

const emit = defineEmits<{ focusNode: [nodeId: string] }>();

const { t } = useI18n();
const keyword = ref('');
const mode = ref<'nodes' | 'outline'>('nodes');
const collapsed = ref(false);
const collapsedCategories = ref<string[]>([]);

const outlineItems = computed(() => {
  const nodes = props.editor.workflow.value?.nodes ?? [];
  const edges = props.editor.workflow.value?.edges ?? [];
  const positions = resolvePositions(
    nodes,
    edges,
    props.editor.workflow.value?.layout,
  );
  return nodes
    .map((node) => ({ node, pos: positions[node.nodeId] ?? { x: 0, y: 0 } }))
    .sort((a, b) => a.pos.x - b.pos.x || a.pos.y - b.pos.y)
    .map((item) => item.node);
});

const modeOptions = computed(() => [
  {
    label: t('pages.ai.agent.orchTabComponents'),
    value: 'nodes',
    icon: h(AppstoreOutlined),
  },
  {
    label: `${t('pages.ai.agent.orchTabOutline')} ${outlineItems.value.length}`,
    value: 'outline',
    icon: h(NodeIndexOutlined),
  },
]);

const filteredGroups = computed(() => {
  const query = keyword.value.trim().toLowerCase();
  const groups = props.editor.categories.value;
  if (!query) {
    return groups;
  }
  return groups
    .map((group) => ({
      category: group.category,
      items: group.items.filter(
        (item) =>
          item.displayName.toLowerCase().includes(query) ||
          item.type.toLowerCase().includes(query),
      ),
    }))
    .filter((group) => group.items.length > 0);
});

const issueNodeIds = computed(
  () =>
    new Set(
      props.editor.issues.value
        .map((issue) => issue.nodeId)
        .filter((id): id is string => Boolean(id)),
    ),
);

function handleRailClick(target: 'nodes' | 'outline') {
  if (!collapsed.value && mode.value === target) {
    collapsed.value = true;
    return;
  }
  collapsed.value = false;
  mode.value = target;
}

function toggleCategory(category: string) {
  collapsedCategories.value = collapsedCategories.value.includes(category)
    ? collapsedCategories.value.filter((item) => item !== category)
    : [...collapsedCategories.value, category];
}

function isCategoryCollapsed(category: string) {
  return !keyword.value.trim() && collapsedCategories.value.includes(category);
}

function onDragStart(event: DragEvent, type: string) {
  if (event.dataTransfer) {
    event.dataTransfer.setData('application/x-ai-node', type);
    event.dataTransfer.effectAllowed = 'copy';
  }
}

function displayTitle(node: { displayName?: null | string; name: string }) {
  return node.displayName?.trim() || node.name;
}

/** 后端描述固定「前缀：细节」格式；副标题常显后，tooltip 只补细节约束 */
function descriptionDetail(description?: null | string) {
  const text = description?.trim() ?? '';
  const index = text.indexOf('：');
  return index > 0 ? text.slice(index + 1) : text;
}

function locateNode(nodeId: string) {
  props.editor.selectNode(nodeId);
  emit('focusNode', nodeId);
}
</script>

<template>
  <aside
    class="bg-card flex shrink-0 flex-col overflow-hidden rounded-lg border transition-all"
    :class="collapsed ? 'w-[44px]' : 'w-[236px]'"
  >
    <div
      v-if="collapsed"
      class="flex flex-1 flex-col items-center gap-1.5 py-2"
    >
      <Tooltip placement="right">
        <template #title>{{ t('pages.ai.agent.orchTabComponents') }}</template>
        <a-button
          size="small"
          :type="mode === 'nodes' ? 'primary' : 'text'"
          @click="handleRailClick('nodes')"
        >
          <AppstoreOutlined />
        </a-button>
      </Tooltip>
      <Tooltip placement="right">
        <template #title>
          {{ t('pages.ai.agent.orchTabOutline') }} ({{ outlineItems.length }})
        </template>
        <a-button
          size="small"
          :type="mode === 'outline' ? 'primary' : 'text'"
          class="relative"
          @click="handleRailClick('outline')"
        >
          <NodeIndexOutlined />
          <span
            v-if="issueNodeIds.size > 0"
            class="absolute top-0.5 right-0.5 size-1.5 rounded-full bg-red-500"
          ></span>
        </a-button>
      </Tooltip>
      <Tooltip placement="right">
        <template #title>{{ t('pages.ai.agent.orchExpandPalette') }}</template>
        <a-button
          size="small"
          type="text"
          class="mt-auto"
          @click="collapsed = false"
        >
          <MenuUnfoldOutlined />
        </a-button>
      </Tooltip>
    </div>

    <template v-else>
      <div class="flex shrink-0 items-center gap-1 border-b px-2 py-2">
        <Segmented
          v-model:value="mode"
          size="small"
          class="min-w-0 flex-1"
          :options="modeOptions"
        />
        <Tooltip>
          <template #title>
            {{ t('pages.ai.agent.orchCollapsePalette') }}
          </template>
          <a-button size="small" type="text" @click="collapsed = true">
            <MenuFoldOutlined class="text-xs" />
          </a-button>
        </Tooltip>
      </div>

      <div
        v-if="mode === 'nodes'"
        class="flex min-h-0 flex-1 flex-col overflow-hidden"
      >
        <div class="shrink-0 px-3 pt-2.5 pb-2">
          <Input
            v-model:value="keyword"
            allow-clear
            size="small"
            :placeholder="t('pages.ai.agent.orchPaletteSearchPlaceholder')"
          >
            <template #prefix>
              <SearchOutlined class="text-muted-foreground" />
            </template>
          </Input>
        </div>
        <div class="min-h-0 flex-1 overflow-y-auto px-2.5 pb-3">
          <div class="text-muted-foreground px-0.5 pb-2 text-[11px] leading-4">
            {{ t('pages.ai.agent.orchPaletteDragHint') }}
          </div>
          <div
            v-for="group in filteredGroups"
            :key="group.category"
            class="mb-2"
          >
            <button
              type="button"
              class="text-muted-foreground hover:text-foreground mb-1 flex w-full cursor-pointer items-center justify-between rounded px-1 py-0.5 text-xs font-medium"
              @click="toggleCategory(group.category)"
            >
              <span class="inline-flex items-center gap-1">
                <DownOutlined
                  class="text-[9px] transition-transform"
                  :class="
                    isCategoryCollapsed(group.category) ? '-rotate-90' : ''
                  "
                />
                {{ group.category }}
              </span>
              <span class="text-[10px]">{{ group.items.length }}</span>
            </button>
            <div
              v-show="!isCategoryCollapsed(group.category)"
              class="space-y-1.5"
            >
              <Tooltip
                v-for="item in group.items"
                :key="item.type"
                placement="right"
                :mouse-enter-delay="0.3"
              >
                <template #title>
                  <div class="orch-palette-tip">
                    <div class="orch-palette-tip-name">
                      {{ item.displayName }}
                    </div>
                    <div
                      v-if="descriptionDetail(item.description)"
                      class="orch-palette-tip-detail"
                    >
                      {{ descriptionDetail(item.description) }}
                    </div>
                  </div>
                </template>
                <div
                  draggable="true"
                  class="group hover:border-primary/50 bg-card hover:bg-primary/5 flex cursor-grab items-center gap-2 rounded-md border px-2 py-1.5 transition-colors active:cursor-grabbing"
                  @dragstart="onDragStart($event, item.type)"
                  @click="editor.addNode(item.type)"
                >
                  <span
                    class="flex size-7 shrink-0 items-center justify-center rounded-md text-sm text-white"
                    :style="{ backgroundColor: nodeAccentColor(item.type) }"
                  >
                    <component :is="nodeTypeIcon(item.type)" />
                  </span>
                  <span class="min-w-0 flex-1">
                    <span class="block truncate text-xs font-medium">
                      {{ item.displayName }}
                    </span>
                    <span
                      class="text-muted-foreground block truncate text-[10px] leading-4"
                    >
                      {{ item.summary }}
                    </span>
                  </span>
                  <PlusOutlined
                    class="text-muted-foreground text-[10px] opacity-0 group-hover:opacity-100"
                  />
                </div>
              </Tooltip>
            </div>
          </div>
          <div
            v-if="filteredGroups.length === 0"
            class="text-muted-foreground py-8 text-center text-xs"
          >
            {{ t('pages.ai.agent.orchPaletteEmpty') }}
          </div>
        </div>
      </div>

      <div v-else class="min-h-0 flex-1 overflow-y-auto p-2">
        <div
          v-if="outlineItems.length === 0"
          class="text-muted-foreground py-8 text-center text-xs"
        >
          {{ t('pages.ai.agent.orchOutlineEmpty') }}
        </div>
        <div
          v-for="node in outlineItems"
          :key="node.nodeId"
          class="group mb-0.5 flex items-center gap-1.5 rounded-md px-2 py-1.5 transition-colors"
          :class="
            editor.selectedNodeId.value === node.nodeId
              ? 'bg-primary/10 text-primary'
              : 'hover:bg-muted/70'
          "
        >
          <button
            type="button"
            class="flex min-w-0 flex-1 cursor-pointer items-center gap-2 text-left"
            @click="locateNode(node.nodeId)"
          >
            <span
              class="size-2 shrink-0 rounded-full"
              :class="
                issueNodeIds.has(node.nodeId) ? 'bg-red-500' : 'bg-primary/70'
              "
            ></span>
            <span class="min-w-0 flex-1">
              <span class="block truncate text-xs font-medium">{{
                displayTitle(node)
              }}</span>
              <span
                class="text-muted-foreground block truncate font-mono text-[10px]"
              >
                {{ node.nodeId }}
              </span>
            </span>
          </button>
        </div>
      </div>
    </template>
  </aside>
</template>

<style scoped>
.orch-palette-tip {
  max-width: 260px;
  white-space: normal;
}

.orch-palette-tip-name {
  font-weight: 600;
}

.orch-palette-tip-detail {
  margin-top: 4px;
  font-size: 11px;
  font-weight: 400;
  line-height: 1.5;
  opacity: 0.78;
}
</style>
