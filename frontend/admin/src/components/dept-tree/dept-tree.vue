<script setup lang="ts">
import type { DeptTree } from '@/api/system/user/model';

import type { PropType } from 'vue';

import { computed, onMounted, ref } from 'vue';

import { getDeptTree } from '@/api/system/user';
import { $t } from '@/locales';
import { isRequestNotifiedError } from '@/utils/http/error';
import {
  ApartmentOutlined,
  SyncOutlined,
  TeamOutlined,
} from '@antdv-next/icons';
import { Empty, Input, Skeleton, SpaceCompact, Tree } from 'antdv-next';

defineOptions({ inheritAttrs: false });

const props = withDefaults(defineProps<Props>(), {
  showSearch: true,
  api: getDeptTree,
});

const emit = defineEmits<{
  /**
   * 点击刷新按钮的事件
   */
  reload: [];
  /**
   * 点击节点的事件
   */
  select: [keys: string[]];
}>();

interface Props {
  /**
   * 调用的接口
   */
  api?: () => Promise<DeptTree[]>;
  /**
   * 是否显示搜索框
   */
  showSearch?: boolean;
}

const selectDeptId = defineModel('selectDeptId', {
  required: true,
  type: Array as PropType<string[]>,
});

const searchValue = defineModel('searchValue', {
  type: String,
  default: '',
});

/** 部门数据源 */
type DeptTreeArray = DeptTree[];
const deptTreeArray = ref<DeptTreeArray>([]);
/** 骨架屏加载 */
const showTreeSkeleton = ref<boolean>(true);

/** 请求序号：刷新与首次加载并发时只采纳最新响应 */
let loadToken = 0;

async function loadTree() {
  const token = ++loadToken;
  showTreeSkeleton.value = true;
  searchValue.value = '';
  selectDeptId.value = [];

  try {
    const ret = await props.api();
    if (token !== loadToken) {
      return;
    }
    deptTreeArray.value = ret;
  } catch (error) {
    if (token !== loadToken) {
      return;
    }
    console.error(error);
    deptTreeArray.value = [];
    if (!isRequestNotifiedError(error)) {
      window.message?.error($t('pages.system.user.deptLoadFailed'));
    }
  } finally {
    if (token === loadToken) {
      showTreeSkeleton.value = false;
    }
  }
}

/** 保留命中节点及其祖先链，避免父节点被过滤后子节点成为孤儿 */
function filterTree(nodes: DeptTreeArray, keyword: string): DeptTreeArray {
  const result: DeptTreeArray = [];
  for (const node of nodes) {
    const lowerKeyword = keyword.toLowerCase();
    const selfMatched = node.label.toLowerCase().includes(lowerKeyword);
    const matchedChildren = node.children?.length
      ? filterTree(node.children, keyword)
      : [];
    if (selfMatched) {
      result.push(node);
    } else if (matchedChildren.length > 0) {
      result.push({ ...node, children: matchedChildren });
    }
  }
  return result;
}

const deptTreeComputed = computed(() => {
  const keyword = searchValue.value.trim();
  if (!keyword) {
    return deptTreeArray.value;
  }
  return filterTree(deptTreeArray.value, keyword);
});

/** 搜索高亮：按小写匹配定位，保留原文大小写 */
function highlightLabel(label: string) {
  const keyword = searchValue.value.trim();
  if (!keyword) {
    return null;
  }
  const index = label.toLowerCase().indexOf(keyword.toLowerCase());
  if (index === -1) {
    return null;
  }
  return {
    after: label.slice(index + keyword.length),
    before: label.slice(0, index),
    match: label.slice(index, index + keyword.length),
  };
}

async function handleReload() {
  await loadTree();
  emit('reload');
}

onMounted(loadTree);

function handleSelect(keys: (number | string)[]) {
  emit('select', keys.map(String));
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
      <div
        class="bg-card flex h-full flex-col overflow-y-auto rounded-[var(--ant-border-radius-lg)]"
      >
        <div class="bg-card sticky top-0 left-0 z-100">
          <div
            class="border-b border-solid px-[8px] py-[8px] text-[16px] font-medium"
            style="border-color: var(--ant-color-border)"
          >
            {{ $t('pages.system.user.deptList') }}
          </div>
          <div v-if="showSearch" class="p-[8px]">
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
        </div>
        <div class="h-full overflow-x-hidden px-[8px]">
          <Tree
            v-bind="$attrs"
            v-if="deptTreeComputed.length > 0"
            v-model:selected-keys="selectDeptId"
            :class="$attrs.class"
            :field-names="{ title: 'label', key: 'id' }"
            :show-line="{ showLeafIcon: false }"
            :tree-data="deptTreeComputed"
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
            <template #titleRender="{ children, label }">
              <span class="inline-flex items-center gap-1">
                <ApartmentOutlined
                  v-if="children && children.length > 0"
                  class="text-[var(--ant-color-text-tertiary)]"
                />
                <TeamOutlined
                  v-else
                  class="text-[var(--ant-color-text-tertiary)]"
                />
                <span v-if="highlightLabel(label)">
                  {{ highlightLabel(label)?.before }}
                  <span class="text-primary">{{
                    highlightLabel(label)?.match
                  }}</span>
                  {{ highlightLabel(label)?.after }}
                </span>
                <span v-else>{{ label }}</span>
              </span>
            </template>
          </Tree>
          <!-- 仅本人数据权限 可以考虑直接不显示 -->
          <div v-else class="mt-5">
            <Empty
              :image="Empty.PRESENTED_IMAGE_SIMPLE"
              :description="$t('pages.system.user.noDeptData')"
            />
          </div>
        </div>
      </div>
    </Skeleton>
  </div>
</template>
