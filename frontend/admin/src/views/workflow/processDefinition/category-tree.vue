<script setup lang="ts">
import type { CategoryTree } from '@/api/workflow/category/model';
import type { Key } from 'antdv-next/dist/table/interface';

import type { PropType } from 'vue';

import { onMounted, ref } from 'vue';

import { categoryTree } from '@/api/workflow/category';
import { SyncOutlined } from '@antdv-next/icons';
import { Input, Skeleton, SpaceCompact, Tree } from 'antdv-next';

defineOptions({ inheritAttrs: false });

withDefaults(
  defineProps<{
    showStartScope?: boolean;
  }>(),
  {
    showStartScope: false,
  },
);

const emit = defineEmits<{
  /**
   * 点击刷新按钮的事件
   */
  reload: [];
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

async function loadTree() {
  showTreeSkeleton.value = true;
  searchValue.value = '';
  selectCode.value = [];

  const treeData = await categoryTree();

  categoryTreeArray.value = treeData;
  showTreeSkeleton.value = false;
}

async function handleReload() {
  await loadTree();
  emit('reload');
}

onMounted(loadTree);

function handleSelect(keys: Key[]) {
  emit('select', keys as string[]);
}
</script>

<template>
  <div :class="$attrs.class">
    <Skeleton
      :loading="showTreeSkeleton"
      :paragraph="{ rows: 8 }"
      active
      class="p-[8px]"
    >
      <div class="bg-card flex h-full flex-col overflow-y-auto rounded-lg">
        <div class="bg-card sticky top-0 left-0 z-100 p-[8px]">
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
        <div class="h-full overflow-x-hidden px-[8px]">
          <Tree
            v-bind="$attrs"
            v-if="categoryTreeArray.length > 0"
            v-model:selected-keys="selectCode"
            :class="$attrs.class"
            :field-names="{ title: 'label', key: 'id' }"
            :show-line="{ showLeafIcon: false }"
            :tree-data="categoryTreeArray"
            :virtual="false"
            default-expand-all
            @select="handleSelect"
            :styles="{
              item: {
                '--ant-tree-node-selected-bg':
                  'var(--ant-color-primary-bg-hover)',
              },
            }"
          >
            <template #titleRender="{ id, label }">
              <span class="flex w-full items-center justify-between gap-2">
                <span class="min-w-0">
                  <span v-if="label.includes(searchValue)">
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
                <a-button
                  v-if="showStartScope"
                  :aria-label="`配置${label}的发起范围`"
                  class="shrink-0"
                  size="small"
                  type="link"
                  @click.stop="emit('startScope', String(id), label)"
                >
                  发起范围
                </a-button>
              </span>
            </template>
          </Tree>
        </div>
      </div>
    </Skeleton>
  </div>
</template>
