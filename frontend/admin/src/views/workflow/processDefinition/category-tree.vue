<script setup lang="ts">
import type { CategoryTree } from '@/api/workflow/category/model';
import type { Key } from 'antdv-next/dist/table/interface';

import type { PropType } from 'vue';

import type { CategoryTreeAction } from './category-tree.types';

import { computed, h, onMounted, ref, watch } from 'vue';

import { categoryTree } from '@/api/workflow/category';
import { $t } from '@/locales';
import {
  FileTextOutlined,
  FolderOutlined,
  MoreOutlined,
  SyncOutlined,
} from '@antdv-next/icons';
import { Dropdown, Input, Skeleton, SpaceCompact, Tree } from 'antdv-next';

import { collectTreeKeys, filterTreeByKeyword } from '../utils/filter-tree';

defineOptions({ inheritAttrs: false });

const props = withDefaults(
  defineProps<{
    /** 节点「⋯」菜单提供的操作；空数组时不渲染入口 */
    actions?: CategoryTreeAction[];
  }>(),
  {
    actions: () => [],
  },
);

const emit = defineEmits<{
  /** 分类增删改后通知父级刷新列表 */
  createChild: [parentId: string, parentLabel: string];
  /** 标题栏「新增」：由父级决定顶级分类的默认上级 */
  createRoot: [];
  /**
   * 点击刷新按钮的事件
   */
  reload: [];
  remove: [id: string, label: string];
  rename: [id: string, label: string];
  /**
   * 点击节点的事件
   */
  select: [keys: string[]];
  startScope: [id: string, label: string];
}>();

const selectCode = defineModel('selectCode', {
  required: true,
  type: Array as PropType<number[] | string[]>,
});

const searchValue = defineModel('searchValue', {
  type: String,
  default: '',
});

const categoryTreeArray = ref<CategoryTree[]>([]);
/** 骨架屏加载 */
const showTreeSkeleton = ref<boolean>(true);
/** 展开键：搜索时自动展开全部命中结果 */
const expandedKeys = ref<Key[]>([]);

const filteredTree = computed(() =>
  filterTreeByKeyword(categoryTreeArray.value, searchValue.value),
);

watch(
  filteredTree,
  () => {
    expandedKeys.value = collectTreeKeys(filteredTree.value);
  },
  { immediate: true },
);

const ACTION_LABELS: Record<CategoryTreeAction, string> = {
  'create-child': 'pages.workflow.category.createChild',
  remove: 'pages.workflow.category.remove',
  rename: 'pages.workflow.category.rename',
  'start-scope': 'pages.workflow.category.startScope',
};

type MenuItem =
  { danger?: boolean; key: string; label: string } | { type: 'divider' };

/** 菜单项只由 actions 决定，与具体节点无关（节点信息在点击时回传） */
const menuItems = computed<MenuItem[]>(() => {
  const items: MenuItem[] = [];
  for (const action of props.actions) {
    if (action === 'remove') {
      continue;
    }
    items.push({ key: action, label: $t(ACTION_LABELS[action]) });
  }
  if (props.actions.includes('remove')) {
    if (items.length > 0) {
      items.push({ type: 'divider' });
    }
    items.push({
      danger: true,
      key: 'remove',
      label: $t(ACTION_LABELS.remove),
    });
  }
  return items;
});

async function loadTree() {
  showTreeSkeleton.value = true;
  searchValue.value = '';
  selectCode.value = [];

  const treeData = await categoryTree();

  categoryTreeArray.value = treeData;
  showTreeSkeleton.value = false;
}

/** 分类增删改后刷新树，保留当前选中与搜索词 */
async function refresh() {
  categoryTreeArray.value = await categoryTree();
}

async function handleReload() {
  await loadTree();
  emit('reload');
}

onMounted(loadTree);

function handleSelect(keys: Key[]) {
  emit('select', keys as string[]);
}

function isActive(id: number | string) {
  return String(selectCode.value[0] ?? '') === String(id);
}

/** 标题栏「新增」入口：与节点菜单的「新增子分类」共用同一权限 */
const canCreate = computed(() => props.actions.includes('create-child'));

/** 有子节点用文件夹图标，叶子节点用文件图标 */
function hasChildren(children?: unknown[]) {
  return Array.isArray(children) && children.length > 0;
}

function handleMenuClick(
  info: { key: number | string },
  id: number | string,
  label: string,
) {
  const value = String(id);
  switch (String(info.key) as CategoryTreeAction) {
    case 'create-child': {
      emit('createChild', value, label);
      break;
    }
    case 'remove': {
      emit('remove', value, label);
      break;
    }
    case 'rename': {
      emit('rename', value, label);
      break;
    }
    case 'start-scope': {
      emit('startScope', value, label);
      break;
    }
    default: {
      break;
    }
  }
}

defineExpose({ refresh });
</script>

<template>
  <div :class="$attrs.class">
    <Skeleton
      :loading="showTreeSkeleton"
      :paragraph="{ rows: 8 }"
      active
      class="h-full"
    >
      <div class="bg-card flex h-full flex-col overflow-hidden rounded-lg">
        <div
          class="flex shrink-0 items-center justify-between border-b px-3 py-2"
        >
          <span class="text-[15px] font-medium">
            {{ $t('pages.workflow.category.title') }}
          </span>
          <a-button
            v-if="canCreate"
            size="small"
            type="link"
            @click="emit('createRoot')"
          >
            {{ $t('pages.common.add') }}
          </a-button>
        </div>
        <div class="shrink-0 p-[8px]">
          <SpaceCompact class="w-full">
            <Input
              v-model:value="searchValue"
              :placeholder="$t('pages.common.search')"
              allow-clear
            />
            <a-button @click="handleReload">
              <SyncOutlined class="text-primary" />
            </a-button>
          </SpaceCompact>
        </div>
        <div
          class="min-h-0 flex-1 overflow-x-hidden overflow-y-auto px-[8px] pb-2"
        >
          <Tree
            v-bind="$attrs"
            v-if="filteredTree.length > 0"
            v-model:expanded-keys="expandedKeys"
            v-model:selected-keys="selectCode"
            :class="$attrs.class"
            :field-names="{ title: 'label', key: 'id' }"
            :show-line="{ showLeafIcon: false }"
            :tree-data="filteredTree"
            :virtual="false"
            block-node
            @select="handleSelect"
            :styles="{
              item: {
                '--ant-tree-node-selected-bg':
                  'var(--ant-color-primary-bg-hover)',
              },
            }"
          >
            <template #titleRender="{ children, id, label }">
              <span
                class="group flex w-full items-center justify-between gap-1"
              >
                <span class="flex min-w-0 items-center gap-1">
                  <component
                    :is="
                      hasChildren(children) ? FolderOutlined : FileTextOutlined
                    "
                    class="shrink-0 text-[var(--ant-color-text-tertiary)]"
                  />
                  <span class="min-w-0">
                    <span v-if="searchValue && label.includes(searchValue)">
                      {{ label.substring(0, label.indexOf(searchValue)) }}
                      <span class="text-primary">{{ searchValue }}</span>
                      {{
                        label.substring(
                          label.indexOf(searchValue) + searchValue.length,
                        )
                      }}
                    </span>
                    <span v-else>{{ label }}</span>
                  </span>
                </span>
                <Dropdown
                  v-if="menuItems.length > 0"
                  :menu="{ items: menuItems }"
                  :trigger="['click']"
                  placement="bottomRight"
                  @menu-click="(info) => handleMenuClick(info, id, label)"
                >
                  <a-button
                    :aria-label="$t('pages.workflow.category.actions')"
                    :class="
                      isActive(id)
                        ? 'opacity-100'
                        : 'pointer-events-none opacity-0 group-focus-within:pointer-events-auto group-focus-within:opacity-100 group-hover:pointer-events-auto group-hover:opacity-100'
                    "
                    class="shrink-0 transition-opacity"
                    :icon="h(MoreOutlined)"
                    size="small"
                    type="text"
                    @click.stop
                  />
                </Dropdown>
              </span>
            </template>
          </Tree>
          <div
            v-if="searchValue.trim() && filteredTree.length === 0"
            class="px-3 py-6 text-center text-xs opacity-60"
          >
            {{ $t('pages.workflow.category.noMatch') }}
          </div>
        </div>
      </div>
    </Skeleton>
  </div>
</template>

<style scoped>
/* 让节点标题撑满整行，「⋯」才能靠右对齐；block-node 只负责节点背景占满 */
:deep(.ant-tree-title) {
  flex: 1;
  min-width: 0;
}
</style>
