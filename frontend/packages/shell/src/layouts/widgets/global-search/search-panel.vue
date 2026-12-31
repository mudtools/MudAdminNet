<script setup lang="ts">
import type { MenuRecordRaw } from '@mud/stores';

import { computed, nextTick, ref, watch } from 'vue';
import { useRouter } from 'vue-router';

import { isHttpUrl, traverseTreeValues, uniqueByField } from '@mud/foundation';
import { VbenIcon, VbenScrollbar } from '@mud/ui/adapter';
import { SearchX, X } from '@mud/ui/icons';
import { useI18n } from '@mud/ui/locales';
import {
  onKeyStroke,
  useEventListener,
  useLocalStorage,
  useThrottleFn,
} from '@vueuse/core';

/** 仅保留展示与跳转所需字段，避免把整棵菜单树写入搜索历史。 */
interface SearchItem {
  icon?: MenuRecordRaw['icon'];
  /** 菜单原始名称（i18n key 或中文），展示时再翻译 */
  name: string;
  path: string;
}

defineOptions({
  name: 'SearchPanel',
});

const props = withDefaults(
  defineProps<{ keyword?: string; menus?: MenuRecordRaw[] }>(),
  {
    keyword: '',
    menus: () => [],
  },
);

const emit = defineEmits<{ close: [] }>();

const { t: $t } = useI18n();

const router = useRouter();
const SEARCH_HISTORY_KEY = 'mud:shell:search-history';
const searchHistory = useLocalStorage<SearchItem[]>(SEARCH_HISTORY_KEY, []);
const activeIndex = ref(-1);
const listRef = ref<HTMLElement | null>(null);
/** 扁平的菜单搜索索引：展示名按当前语言实时翻译，历史记录只保存原始项 */
const searchItems = computed(() => {
  const items: { item: SearchItem; label: string }[] = [];
  traverseTreeValues(props.menus, (menu) => {
    const item: SearchItem = {
      icon: menu.icon,
      name: menu.name,
      path: menu.path,
    };
    items.push({ item, label: $t(menu.name) });
  });
  return items;
});
const searchResults = ref<SearchItem[]>([]);
const isNavigating = ref(false);

/** 去重后的可见结果，列表渲染、键盘导航与删除都必须基于同一份数据。 */
const visibleResults = computed(() =>
  uniqueByField(searchResults.value, 'path'),
);

const handleSearch = useThrottleFn(search, 200);

// 搜索函数，用于根据搜索关键词查找匹配的菜单项
function search(searchKey: string) {
  // 去除搜索关键词的前后空格
  searchKey = searchKey.trim();

  // 如果搜索关键词为空，清空搜索结果并返回
  if (!searchKey) {
    searchResults.value = [];
    activeIndex.value = -1;
    return;
  }
  // 将搜索关键词转换为小写，确保大小写不敏感的搜索
  searchKey = searchKey.toLowerCase();

  // 使用搜索关键词创建正则表达式
  const reg = createSearchReg(searchKey);

  // 遍历搜索索引，名称命中即收集原始项
  const results: SearchItem[] = [];
  for (const { item, label } of searchItems.value) {
    if (reg.test(label.toLowerCase())) {
      results.push(item);
    }
  }

  // 更新搜索结果
  searchResults.value = results;
  activeIndex.value = results.length > 0 ? 0 : -1;
}

// When the keyboard up and down keys move to an invisible place
// the scroll bar needs to scroll automatically
function scrollIntoView() {
  const element = listRef.value?.querySelector(
    `[data-search-item="${activeIndex.value}"]`,
  );

  if (element) {
    element.scrollIntoView({ block: 'nearest' });
  }
}

// enter keyboard event
async function handleEnter(item?: SearchItem) {
  const result = item ?? visibleResults.value[activeIndex.value];
  if (!result) {
    return;
  }
  searchHistory.value = uniqueByField([...searchHistory.value, result], 'path');
  handleClose();
  await nextTick();
  if (isHttpUrl(result.path)) {
    window.open(result.path, '_blank', 'noopener,noreferrer');
  } else {
    void router.push({ path: result.path, replace: true });
  }
}

// Arrow key up
function handleUp() {
  if (visibleResults.value.length === 0) {
    return;
  }
  isNavigating.value = true;
  activeIndex.value--;
  if (activeIndex.value < 0) {
    activeIndex.value = visibleResults.value.length - 1;
  }
  scrollIntoView();
}

// Arrow key down
function handleDown() {
  if (visibleResults.value.length === 0) {
    return;
  }
  isNavigating.value = true;
  activeIndex.value++;
  if (activeIndex.value > visibleResults.value.length - 1) {
    activeIndex.value = 0;
  }
  scrollIntoView();
}

// close search modal
function handleClose() {
  // 未输入关键词时关闭面板保留历史列表，重新打开无需依赖 keyword 变化才能恢复
  searchResults.value = props.keyword ? [] : searchHistory.value;
  activeIndex.value = searchResults.value.length > 0 ? 0 : -1;
  emit('close');
}

// Activate when the mouse moves to a certain line
function handleMouseenter(index: number) {
  if (isNavigating.value) return;
  activeIndex.value = index;
}

function removeItem(item: SearchItem) {
  if (!props.keyword) {
    searchHistory.value = searchHistory.value.filter(
      (candidate) => candidate.path !== item.path,
    );
  }
  searchResults.value = searchResults.value.filter(
    (candidate) => candidate.path !== item.path,
  );
  const maxIndex = Math.max(visibleResults.value.length - 1, 0);
  activeIndex.value = Math.min(Math.max(activeIndex.value, 0), maxIndex);
  scrollIntoView();
}

// 存储所有需要转义的特殊字符
const code = new Set([
  '$',
  '(',
  ')',
  '*',
  '+',
  '.',
  '?',
  '[',
  '\\',
  ']',
  '^',
  '{',
  '|',
  '}',
]);

// 转换函数，用于转义特殊字符
function transform(c: string) {
  // 如果字符在特殊字符列表中，返回转义后的字符
  // 如果不在，返回字符本身
  return code.has(c) ? `\\${c}` : c;
}

// 创建搜索正则表达式
function createSearchReg(key: string) {
  // 将输入的字符串拆分为单个字符
  // 对每个字符进行转义
  // 然后用'.*'连接所有字符，创建正则表达式
  const keys = [...key].map((item) => transform(item)).join('.*');
  // 返回创建的正则表达式
  return new RegExp(`.*${keys}.*`);
}

watch(
  () => props.keyword,
  (val) => {
    if (val) {
      handleSearch(val);
    } else {
      searchResults.value = searchHistory.value;
      activeIndex.value = searchResults.value.length > 0 ? 0 : -1;
    }
  },
  { immediate: true },
);

// 菜单或语言变化后，翻译后的搜索索引同步刷新
watch(searchItems, () => {
  if (props.keyword) {
    search(props.keyword);
  } else {
    searchResults.value = searchHistory.value;
  }
});

// enter search
onKeyStroke('Enter', () => void handleEnter());
// Monitor keyboard arrow keys
onKeyStroke('ArrowUp', handleUp);
onKeyStroke('ArrowDown', handleDown);
// esc close
onKeyStroke('Escape', handleClose);

useEventListener('mousemove', () => {
  isNavigating.value = false;
});
</script>

<template>
  <VbenScrollbar>
    <div class="flex! h-full justify-center px-2 sm:max-h-112.5">
      <!-- 无搜索结果 -->
      <div
        v-if="keyword && visibleResults.length === 0"
        class="text-muted-foreground text-center"
      >
        <SearchX class="mx-auto mt-4 size-12" />
        <p class="mt-6 mb-10 text-xs">
          {{ $t('ui.widgets.search.noResults') }}
          <span class="text-foreground text-sm font-medium">
            "{{ keyword }}"
          </span>
        </p>
      </div>
      <!-- 历史搜索记录 & 没有搜索结果 -->
      <div
        v-if="!keyword && visibleResults.length === 0"
        class="text-muted-foreground text-center"
      >
        <p class="my-10 text-xs">
          {{ $t('ui.widgets.search.noRecent') }}
        </p>
      </div>

      <ul v-show="visibleResults.length > 0" ref="listRef" class="w-full">
        <li
          v-if="searchHistory.length > 0 && !keyword"
          class="text-muted-foreground mb-2 text-xs"
        >
          {{ $t('ui.widgets.search.recent') }}
        </li>
        <li
          v-for="(item, index) in visibleResults"
          :key="item.path"
          :class="
            activeIndex === index
              ? 'active bg-primary text-primary-foreground'
              : ''
          "
          :data-index="index"
          :data-search-item="index"
          class="group flex-center bg-accent mb-3 w-full cursor-pointer rounded-lg p-4"
          @click="handleEnter(item)"
          @mouseenter="handleMouseenter(index)"
        >
          <VbenIcon :icon="item.icon" class="mr-2 size-5 shrink-0" fallback />

          <span class="flex-1">{{ $t(item.name) }}</span>
          <div
            class="flex-center hover:text-primary-foreground dark:hover:bg-accent rounded-full p-1 hover:scale-110"
            @click.stop="removeItem(item)"
          >
            <X class="size-4" />
          </div>
        </li>
      </ul>
    </div>
  </VbenScrollbar>
</template>
