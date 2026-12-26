<script lang="ts" setup>
import type { WorkflowEditorApi } from '../../composables/workflow-editor-types';

import { computed, h, ref } from 'vue';
import { useI18n } from 'vue-i18n';

import {
  AppstoreOutlined,
  DeleteOutlined,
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

const modeOptions = computed(() => [
  {
    label: t('pages.ai.agent.orchTabComponents'),
    value: 'nodes',
    icon: h(AppstoreOutlined),
  },
  {
    label: t('pages.ai.agent.orchTabOutline'),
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

const issueNodeIds = computed(
  () =>
    new Set(
      props.editor.issues.value
        .map((issue) => issue.nodeId)
        .filter((id): id is string => Boolean(id)),
    ),
);

function onDragStart(event: DragEvent, type: string) {
  if (event.dataTransfer) {
    event.dataTransfer.setData('application/x-ai-node', type);
    event.dataTransfer.effectAllowed = 'copy';
  }
}

function displayTitle(node: { displayName?: null | string; name: string }) {
  return node.displayName?.trim() || node.name;
}
</script>

<template>
  <aside
    class="bg-card flex min-h-0 flex-col overflow-hidden rounded-lg border"
  >
    <div class="shrink-0 border-b px-3 py-2.5">
      <Segmented v-model:value="mode" block :options="modeOptions" />
    </div>

    <div
      v-if="mode === 'nodes'"
      class="flex min-h-0 flex-1 flex-col overflow-hidden"
    >
      <div class="shrink-0 px-3 pt-2.5 pb-2">
        <Input
          v-model:value="keyword"
          allow-clear
          :placeholder="t('pages.ai.agent.orchPaletteSearchPlaceholder')"
        >
          <template #prefix>
            <SearchOutlined class="text-muted-foreground" />
          </template>
        </Input>
      </div>
      <div class="min-h-0 flex-1 overflow-y-auto px-3 pb-3">
        <div class="text-muted-foreground pb-2 text-[11px] leading-4">
          {{ t('pages.ai.agent.orchPaletteDragHint') }}
        </div>
        <div v-for="group in filteredGroups" :key="group.category" class="mb-3">
          <div
            class="text-muted-foreground mb-1.5 flex items-center justify-between text-xs font-medium"
          >
            <span>{{ group.category }}</span>
            <span class="text-[10px]">{{ group.items.length }}</span>
          </div>
          <div class="space-y-1.5">
            <div
              v-for="item in group.items"
              :key="item.type"
              draggable="true"
              class="group hover:border-primary/50 bg-card hover:bg-primary/5 flex cursor-grab items-center gap-2 rounded-md border px-2 py-1.5 transition-colors active:cursor-grabbing"
              :title="item.description"
              @dragstart="onDragStart($event, item.type)"
              @click="editor.addNode(item.type)"
            >
              <span
                class="flex size-7 shrink-0 items-center justify-center rounded-md text-sm text-white"
                :style="{ backgroundColor: nodeAccentColor(item.type) }"
              >
                <component :is="nodeTypeIcon(item.type)" />
              </span>
              <span class="min-w-0 flex-1 truncate text-xs font-medium">
                {{ item.displayName }}
              </span>
              <PlusOutlined
                class="text-muted-foreground text-[10px] opacity-0 group-hover:opacity-100"
              />
            </div>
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
        class="group mb-0.5 flex items-center gap-2 rounded-md px-2 py-1.5 transition-colors"
        :class="
          editor.selectedNodeId.value === node.nodeId
            ? 'bg-primary/10 text-primary'
            : 'hover:bg-muted/70'
        "
      >
        <button
          type="button"
          class="flex min-w-0 flex-1 items-center gap-2 text-left"
          @click="
            editor.selectNode(node.nodeId);
            emit('focusNode', node.nodeId);
          "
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
        <Tooltip>
          <template #title>
            {{ t('pages.ai.agent.orchLocateNode') }}
          </template>
          <a-button
            size="small"
            type="text"
            @click="
              editor.selectNode(node.nodeId);
              emit('focusNode', node.nodeId);
            "
          >
            <template #icon>
              <NodeIndexOutlined class="text-xs" />
            </template>
          </a-button>
        </Tooltip>
        <a-button
          v-if="node.type !== 'Begin'"
          size="small"
          type="text"
          danger
          class="opacity-0 group-hover:opacity-100"
          :title="t('pages.ai.agent.nodeDelete')"
          @click.stop="editor.removeNode(node.nodeId)"
        >
          <template #icon>
            <DeleteOutlined class="text-xs" />
          </template>
        </a-button>
      </div>
    </div>
  </aside>
</template>
