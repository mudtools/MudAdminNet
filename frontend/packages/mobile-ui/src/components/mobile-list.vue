<template>
  <VanList
    ref="listRef"
    class="mud-mobile-list"
    :loading="loading"
    :finished="finished"
    :error="error"
    :disabled="disabled"
    :offset="offset"
    :direction="direction"
    :loading-text="loadingText"
    :finished-text="finishedText"
    :error-text="errorText"
    :immediate-check="immediateCheck"
    :scroller="resolvedScroller"
    @load="emit('load')"
    @update:loading="emit('update:loading', $event)"
    @update:error="emit('update:error', $event)"
  >
    <slot />
    <template #loading>
      <slot name="loading" />
    </template>
    <template #finished>
      <slot name="finished" />
    </template>
    <template #error>
      <slot name="error" />
    </template>
  </VanList>
</template>

<script setup lang="ts">
import { computed, onMounted, ref } from 'vue';
import { List as VanList } from 'vant/es/list';
import type { ListInstance } from 'vant/es/list';
import type {
  MobileListInstance,
  MobileListProps,
} from '../types';

const props = withDefaults(
  defineProps<MobileListProps>(),
  {
    loading: false,
    finished: false,
    error: false,
    disabled: false,
    offset: 300,
    direction: 'down',
    loadingText: '加载中...',
    finishedText: '没有更多了',
    errorText: '加载失败，点击重试',
    immediateCheck: true,
  },
);

const emit = defineEmits<{
  load: [];
  'update:loading': [loading: boolean];
  'update:error': [error: boolean];
}>();

const listRef = ref<ListInstance>();
const defaultScroller = ref<Element>();

const resolvedScroller = computed(() => {
  if (typeof props.scroller === 'string') {
    return document.querySelector(props.scroller) ?? defaultScroller.value;
  }
  return props.scroller || defaultScroller.value;
});

onMounted(() => {
  const content = listRef.value?.$el?.parentElement;
  if (content) defaultScroller.value = content;
});

defineExpose({
  check: () => listRef.value?.check(),
} satisfies MobileListInstance);
</script>
